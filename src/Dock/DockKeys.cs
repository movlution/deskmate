using System;
using System.Collections.Generic;
using System.Reflection;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Deskmate
{
    // Win keys open Deskmate Start and cards
    sealed class StartKey
    {
        public event Action<string> Pressed;

        // Holds the focus on an empty desktop
        public IntPtr KeeperHandle { get { var k = keeper; return k != null ? k.Handle : IntPtr.Zero; } }

        // Hook thread: hook only, never blocked
        Thread hookThread, helpThread;
        uint hookId, helpId;
        IntPtr hook;
        HookProc proc;
        volatile bool stopping, externalWinActive;
        bool raycastUsesWin = true, otherExternalWin;
        IntPtr extProc, extHwnd;
        uint trackedPid;
        readonly HashSet<uint> seenPids = new HashSet<uint>();
        readonly WinGesture gesture = new WinGesture();
        readonly OwnedReleases ownedReleases = new OwnedReleases();
        volatile HashSet<uint> bypassPids = new HashSet<uint>();
        IntPtr bypassForeground;

        // Helper thread: focus keeper, Start watcher, log
        Keeper keeper;
        IntPtr desk, foregroundWatch, shownWatch, uncloakedWatch, createdWatch;
        Native.WinEventProc watchProc;
        bool parked, handedBack;

        static readonly string[] BypassProcs = { "mstsc", "vmconnect", "vmware-view", "VirtualBoxVM" };

        const int VkLWin = 0x5B, VkRWin = 0x5C, VkEsc = 0x1B, VkShift = 0x10, VkCtrl = 0x11, VkAlt = 0x12;
        // Unassigned key; hides lone Win
        const ushort Mask = 0xE8;
        const int ActionMsg = 0x8001, RefreshMsg = 0x8002, RehookMsg = 0x8003, ParkTimer = 2, CheckTimer = 3;
        const uint ForegroundEvent = 3, CreatedEvent = 0x8000, ShownEvent = 0x8002, UncloakedEvent = 0x8018;
        // Marks the keys we send ourselves
        static readonly IntPtr Mine = (IntPtr)0x54455049;

        [StructLayout(LayoutKind.Sequential)]
        struct KeyInfo { public uint Vk, Scan, Flags, Time; public IntPtr Extra; }

        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

        [StructLayout(LayoutKind.Explicit, Size = 40)]
        struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }

        [StructLayout(LayoutKind.Sequential)]
        struct GuiInfo { public int Size, Flags; public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret; public int L, T, R, B; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PROCESSENTRY32W
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szExeFile;
        }

        delegate IntPtr HookProc(int code, IntPtr msg, IntPtr info);
        delegate bool EnumProc(IntPtr h, IntPtr l);

        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr msg, IntPtr info);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, Native.WinEventProc fn, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] static extern int GetMessage(out Native.MSG msg, IntPtr h, uint min, uint max);
        [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref Native.MSG msg);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc fn, IntPtr l);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int size);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int index, int value);
        const int NoActivate = 0x08000000;
        [DllImport("user32.dll")] static extern IntPtr SetTimer(IntPtr h, IntPtr id, uint ms, IntPtr fn);
        [DllImport("user32.dll")] static extern bool KillTimer(IntPtr h, IntPtr id);
        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr p, int flags, StringBuilder path, ref int size);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32W pe);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32W pe);

        // Invisible focus holder. The desktop hides its keys from
        // every app, so Deskmate holds the focus while it shows.
        sealed class Keeper : NativeWindow
        {
            public Action<int> Due;
            public Func<int, IntPtr, IntPtr, bool> Key;

            // Always shown: hiding an active window hands focus elsewhere
            public Keeper()
            {
                CreateHandle(new CreateParams { Style = unchecked((int)0x80000000), ExStyle = 0x80 | 0x80000 | 0x8 | NoActivate, X = -32000, Y = -32000, Width = 1, Height = 1 });
                SetLayeredWindowAttributes(Handle, 0, 1, 2);
                ShowWindow(Handle, 8);
            }

            public void Take()
            {
                SetWindowLong(Handle, -20, GetWindowLong(Handle, -20) & ~NoActivate);
                if (!SetForegroundWindow(Handle)) ShellApp.Activate(Handle);
            }

            // Not picked when other windows close
            public void Rest() { SetWindowLong(Handle, -20, GetWindowLong(Handle, -20) | NoActivate); }

            public void Later(int id, uint ms) { SetTimer(Handle, (IntPtr)id, ms, IntPtr.Zero); }

            protected override void WndProc(ref Message m)
            {
                switch (m.Msg)
                {
                    case 0x113:
                        KillTimer(Handle, m.WParam);
                        if (Due != null) Due(m.WParam.ToInt32());
                        return;
                    case 0x100:
                    case 0x104:
                        if (Key != null && Key(m.Msg, m.WParam, m.LParam)) return;
                        break;
                    // Alt+F4 must never close it
                    case 0x10:
                        return;
                    case 0x112:
                        if ((m.WParam.ToInt64() & 0xFFF0) == 0xF060) return;
                        break;
                }
                base.WndProc(ref m);
            }
        }

        public void Start()
        {
            if (hookThread != null) return;
            helpThread = Loop("start helper", delegate
            {
                helpId = GetCurrentThreadId();
                try { keeper = new Keeper { Due = OnTimer, Key = OnKeeperKey }; }
                catch (Exception ex) { Log.Write("start key: keeper " + ex.Message); }
                var foreground = GetForegroundWindow();
                UpdateBypass(foreground, ProcessName(foreground));
                RefreshExternalWin(true);
                watchProc = OnShellEvent;
                foregroundWatch = Watch(ForegroundEvent);
                createdWatch = Watch(CreatedEvent);
                shownWatch = Watch(ShownEvent);
                uncloakedWatch = Watch(UncloakedEvent);
                if (keeper != null && IsDesktop(foreground) && !externalWinActive) keeper.Later(ParkTimer, 350);
            }, OnHelpMessage, delegate
            {
                if (foregroundWatch != IntPtr.Zero) UnhookWinEvent(foregroundWatch);
                if (createdWatch != IntPtr.Zero) UnhookWinEvent(createdWatch);
                if (shownWatch != IntPtr.Zero) UnhookWinEvent(shownWatch);
                if (uncloakedWatch != IntPtr.Zero) UnhookWinEvent(uncloakedWatch);
                ClearTrackedExternal();
                // Leave the desktop as it was
                if (keeper != null && GetForegroundWindow() == keeper.Handle && IsWindow(desk)) SetForegroundWindow(desk);
                if (keeper != null) keeper.DestroyHandle();
                keeper = null;
            });
            hookThread = Loop("start key", delegate
            {
                hookId = GetCurrentThreadId();
                proc = OnKey;
                Hook();
            }, delegate (Native.MSG m)
            {
                if (m.message == RehookMsg && !Held(VkLWin) && !Held(VkRWin))
                {
                    gesture.Reset();
                    Hook();
                }
            }, delegate
            {
                if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
                hook = IntPtr.Zero;
            });
        }

        IntPtr Watch(uint kind)
        {
            IntPtr handle = SetWinEventHook(kind, kind, IntPtr.Zero, watchProc, 0, 0, 0);
            if (handle == IntPtr.Zero) Log.Write("start key: could not watch shell event " + kind);
            return handle;
        }

        public void Stop()
        {
            if (hookThread == null) return;
            stopping = true;
            PostThreadMessage(hookId, 0x12, IntPtr.Zero, IntPtr.Zero);
            PostThreadMessage(helpId, 0x12, IntPtr.Zero, IntPtr.Zero);
            hookThread.Join(1000);
            helpThread.Join(1000);
            hookThread = helpThread = null;
        }

        // A thread with its own message loop
        Thread Loop(string name, Action begin, Action<Native.MSG> own, Action end)
        {
            var ready = new TaskCompletionSource();
            var t = new Thread(delegate ()
            {
                Native.PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
                try
                {
                    begin();
                    ready.SetResult();
                    while (!stopping && GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
                    {
                        if (m.hwnd == IntPtr.Zero && m.message >= 0x8000) own(m);
                        else DispatchMessage(ref m);
                    }
                }
                finally { end(); }
            }) { IsBackground = true, Name = name };
            t.Start();
            ready.Task.Wait(2000);
            return t;
        }

        void Hook()
        {
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
            hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) Log.Write("start key: hook " + Marshal.GetLastWin32Error());
        }

        IntPtr OnKey(int code, IntPtr msg, IntPtr info)
        {
            if (code < 0 || stopping) return CallNextHookEx(hook, code, msg, info);
            var k = Marshal.PtrToStructure<KeyInfo>(info);
            int m = msg.ToInt32();
            bool down = m == 0x100 || m == 0x104;
            bool win = k.Vk == VkLWin || k.Vk == VkRWin;
            if (k.Extra == Mine) return CallNextHookEx(hook, code, msg, info);
            // Win-up can land on a different input desktop after Win+L.
            if (win && down && gesture.WinHeld) gesture.SyncWinKeys(Held(VkLWin), Held(VkRWin));
            bool startCandidate = down && (win || k.Vk == VkEsc) && !gesture.WinHeld;
            bool bypass = startCandidate && (externalWinActive || IsBypassedForeground());
            if (startCandidate) PostThreadMessage(helpId, RefreshMsg, IntPtr.Zero, IntPtr.Zero);
            bool checkModifiers = down && (startCandidate || gesture.WinHeld);
            bool ctrl = checkModifiers && Held(VkCtrl);
            bool otherModifier = checkModifiers && (Held(VkShift) || Held(VkAlt));
            bool mouse = win && !down && (Held(0x01) || Held(0x02) || Held(0x04));
            bool consume = gesture.Handle(k.Vk, down, bypass, ctrl, otherModifier, mouse, out uint action, out bool mask);
            if (mask)
            {
                ownedReleases.Remember(k.Time);
                // Queue the mask and replacement release in order. If injection is blocked,
                // let the physical release through so Win cannot stay logically down.
                consume = MaskRelease((ushort)k.Vk);
            }
            if (action != 0) PostThreadMessage(helpId, ActionMsg, (IntPtr)action, IntPtr.Zero);
            return consume ? (IntPtr)1 : CallNextHookEx(hook, code, msg, info);
        }

        internal sealed class WinGesture
        {
            int held;
            bool bypass, used, passed;
            // One bit for each captured letter plus Escape.
            uint eaten;

            public bool WinHeld => held != 0;

            public void SyncWinKeys(bool left, bool right)
            {
                held &= (left ? 1 : 0) | (right ? 2 : 0);
            }

            public void Reset()
            {
                held = 0;
                eaten = 0;
            }

            public bool Handle(uint vk, bool down, bool yield, bool ctrl, bool otherModifier, bool mouse, out uint action, out bool mask)
            {
                action = 0;
                mask = false;
                uint bit = vk == VkEsc ? 1u << 26 : vk >= 'A' && vk <= 'Z' ? 1u << (int)(vk - 'A') : 0;
                if ((eaten & bit) != 0)
                {
                    if (!down) eaten &= ~bit;
                    return true;
                }
                int win = vk == VkLWin ? 1 : vk == VkRWin ? 2 : 0;
                if (win != 0)
                {
                    if (down)
                    {
                        if (held == 0)
                        {
                            bypass = yield;
                            used = passed = ctrl || otherModifier;
                        }
                        else if ((held & win) == 0) used = true;
                        held |= win;
                    }
                    else if ((held & win) != 0)
                    {
                        held &= ~win;
                        if (mouse) used = passed = true;
                        mask = !bypass && !passed;
                        if (mask && !used) action = VkEsc;
                    }
                    return false;
                }
                if (!down) return false;
                if (WinHeld)
                {
                    used = true;
                    if (bypass || ctrl || otherModifier || Letter(vk) == null)
                    {
                        passed = true;
                        return false;
                    }
                }
                else if (vk != VkEsc || yield || !ctrl || otherModifier) return false;
                eaten |= bit;
                action = vk;
                return true;
            }
        }

        void OnHelpMessage(Native.MSG m)
        {
            if (m.message == ActionMsg)
            {
                uint action = (uint)m.wParam.ToInt64();
                Raise(action == VkEsc ? "start" : Letter(action));
            }
            else if (m.message == RefreshMsg && keeper != null) keeper.Later(CheckTimer, 100);
        }

        void OnTimer(int id)
        {
            if (id == ParkTimer) Park();
            else if (id == CheckTimer) RefreshExternalWin(false);
        }

        static bool IsDesktop(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            if (h == GetShellWindow()) return true;
            string cls = ClassOf(h);
            return cls == "Progman" || cls == "WorkerW";
        }

        // Empty desktop in front: Deskmate holds the focus so Win reaches it
        void Park()
        {
            var fg = GetForegroundWindow();
            if (keeper == null || handedBack || IsExternalWinActive() || !IsDesktop(fg)) return;
            // Menu, drag or rename on the desktop: wait
            uint pid, tid = Native.GetWindowThreadProcessId(fg, out pid);
            var gi = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) };
            bool busy = GetGUIThreadInfo(tid, ref gi) && ((gi.Flags & 0x1E) != 0 || gi.Capture != IntPtr.Zero || gi.Caret != IntPtr.Zero);
            if (busy || Held(0x01) || Held(0x02)) return;
            desk = fg;
            keeper.Take();
            parked = GetForegroundWindow() == keeper.Handle;
        }

        // Any other key while parked: the desktop gets focus back, and the key
        bool OnKeeperKey(int msg, IntPtr w, IntPtr l)
        {
            int vk = w.ToInt32();
            if (!parked || vk == VkLWin || vk == VkRWin || vk == Mask || Held(VkLWin) || Held(VkRWin)) return false;
            parked = false;
            handedBack = true;
            if (!IsWindow(desk)) return false;
            SetForegroundWindow(desk);
            keeper.Rest();
            if (vk == VkShift || vk == VkCtrl || vk == VkAlt) return true;
            uint pid, tid = Native.GetWindowThreadProcessId(desk, out pid);
            var gi = new GuiInfo { Size = Marshal.SizeOf(typeof(GuiInfo)) };
            IntPtr target = GetGUIThreadInfo(tid, ref gi) && gi.Focus != IntPtr.Zero ? gi.Focus : DesktopList(desk);
            PostMessage(target, msg, w, l);
            return true;
        }

        static IntPtr DesktopList(IntPtr top)
        {
            var view = FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
            var list = view != IntPtr.Zero ? FindWindowEx(view, IntPtr.Zero, "SysListView32", null) : IntPtr.Zero;
            return list != IntPtr.Zero ? list : top;
        }

        static string ClassOf(IntPtr h)
        {
            var c = new StringBuilder(64);
            GetClassName(h, c, 64);
            return c.ToString();
        }

        static string ProcessName(IntPtr h)
        {
            if (h == IntPtr.Zero) return "";
            uint pid;
            Native.GetWindowThreadProcessId(h, out pid);
            IntPtr p = OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return "";
            try
            {
                var sb = new StringBuilder(520);
                int size = sb.Capacity;
                return QueryFullProcessImageName(p, 0, sb, ref size) ? System.IO.Path.GetFileNameWithoutExtension(sb.ToString()) : "";
            }
            finally { CloseHandle(p); }
        }

        void OnShellEvent(IntPtr h, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (stopping || obj != 0 || child != 0 || hwnd == IntPtr.Zero) return;
            bool foreground = ev == ForegroundEvent;
            if (!foreground && GetAncestor(hwnd, 2) != hwnd) return;
            if (ev == CreatedEvent)
            {
                QueueDiscovery(hwnd);
                return;
            }
            if (keeper != null && hwnd == keeper.Handle)
            {
                if (foreground && GetForegroundWindow() == hwnd && IsDesktop(desk)) parked = true;
                return;
            }
            string exe = ProcessName(hwnd);
            bool start = string.Equals(exe, "StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase);
            bool search = foreground && string.Equals(exe, "SearchHost", StringComparison.OrdinalIgnoreCase);
            if (start || search)
            {
                if (Volatile.Read(ref bypassForeground) == IntPtr.Zero && !IsBypassedForeground() && !IsExternalWinActive() && IsWindowVisible(hwnd)
                    && !(DwmGetWindowAttribute(hwnd, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0))
                    StartCameUp(hwnd, time, start);
                return;
            }
            QueueDiscovery(hwnd);
            if (!foreground || GetForegroundWindow() != hwnd) return;
            UpdateBypass(hwnd, exe);
            parked = false;
            if (IsDesktop(hwnd))
            {
                if (keeper != null && !handedBack && !IsExternalWinActive()) keeper.Later(ParkTimer, 350);
            }
            else
            {
                handedBack = false;
                if (keeper != null) keeper.Rest();
            }
        }

        void QueueDiscovery(IntPtr hwnd)
        {
            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            if (seenPids.Count >= 512) seenPids.Clear();
            if (pid != 0 && seenPids.Add(pid) && keeper != null) keeper.Later(CheckTimer, 100);
        }

        internal sealed class OwnedReleases
        {
            readonly long[] times = new long[16];
            int next;

            public OwnedReleases() { Array.Fill(times, -1); }

            public void Remember(uint time)
            {
                Volatile.Write(ref times[next], time);
                next = (next + 1) % times.Length;
            }

            public bool Includes(uint time)
            {
                for (int i = 0; i < times.Length; i++)
                {
                    long release = Volatile.Read(ref times[i]);
                    if (release >= 0 && unchecked(time - (uint)release) <= 500) return true;
                }
                return false;
            }
        }

        void StartCameUp(IntPtr hwnd, uint time, bool start)
        {
            // A shown/uncloaked Start can cover the card without ever owning the foreground.
            if (!ShowWindowAsync(hwnd, 0)) Log.Write("start key: could not queue native Start dismissal");
            bool keyed = ownedReleases.Includes(time);
            Raise(keyed ? "refocus-start" : "native-start");
            if (!keyed && start) PostThreadMessage(hookId, RehookMsg, IntPtr.Zero, IntPtr.Zero);
        }

        static bool Held(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        static string Letter(uint vk)
        {
            switch (vk)
            {
                case 0x53: return "search";
                case 0x41: return "quick";
                case 0x4E: return "cal";
                case 0x57: return "weather";
                case 0x58: return "menu";
                case 0x54: return "dockkeys";
            }
            return null;
        }

        static INPUT[] MaskedRelease(ushort vk)
        {
            return new[]
            {
                new INPUT { type = 1, ki = new KEYBDINPUT { wVk = Mask, dwExtraInfo = Mine } },
                new INPUT { type = 1, ki = new KEYBDINPUT { wVk = Mask, dwFlags = 2, dwExtraInfo = Mine } },
                new INPUT { type = 1, ki = new KEYBDINPUT { wVk = vk, dwFlags = 3, dwExtraInfo = Mine } },
            };
        }

        static readonly INPUT[] LeftRelease = MaskedRelease(VkLWin), RightRelease = MaskedRelease(VkRWin);
        static readonly int InputSize = Marshal.SizeOf<INPUT>();

        static bool MaskRelease(ushort vk) => SendInput(3, vk == VkLWin ? LeftRelease : RightRelease, InputSize) == 3;

        void Raise(string what)
        {
            var h = Pressed;
            if (h != null) try { h(what); } catch (Exception ex) { Log.Write("start key: " + ex.Message); }
        }

        bool IsBypassedForeground()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            if (Volatile.Read(ref bypassForeground) == fg) return true;
            var pids = bypassPids;
            if (pids.Count == 0) return false;
            Native.GetWindowThreadProcessId(fg, out uint pid);
            return pids.Contains(pid);
        }

        void UpdateBypass(IntPtr fg, string exe)
        {
            bool bypass = ClassOf(fg) == "TscShellContainerClass";
            for (int i = 0; i < BypassProcs.Length; i++)
                if (string.Equals(exe, BypassProcs[i], StringComparison.OrdinalIgnoreCase)) bypass = true;
            if (GetForegroundWindow() == fg) Volatile.Write(ref bypassForeground, bypass ? fg : IntPtr.Zero);
        }

        static bool IsRaycastHookAlive()
        {
            return FindWindowEx(IntPtr.Zero, IntPtr.Zero, "RaycastUIAccessCallbacks", null) != IntPtr.Zero
                && (FindWindowEx(IntPtr.Zero, IntPtr.Zero, "RaycastUIAccessHelper", null) != IntPtr.Zero
                    || FindWindowEx((IntPtr)(-3), IntPtr.Zero, "RaycastKeyboardHookLiveness", null) != IntPtr.Zero);
        }

        static bool IsOtherHookWindowAlive()
        {
            return FindWindowEx(IntPtr.Zero, IntPtr.Zero, "OpenShell.CStartHookWindow", null) != IntPtr.Zero
                || FindWindowEx(IntPtr.Zero, IntPtr.Zero, "ClassicShell.CStartHookWindow", null) != IntPtr.Zero
                || FindWindowEx(IntPtr.Zero, IntPtr.Zero, "StartAllBack.Hook", null) != IntPtr.Zero;
        }

        bool IsTrackedExternalAlive()
        {
            if (!otherExternalWin) return false;
            if (extProc != IntPtr.Zero && WaitForSingleObject(extProc, 0) != 0x00000102) return false;
            return extHwnd == IntPtr.Zero || IsWindow(extHwnd);
        }

        bool IsExternalWinActive()
        {
            if (IsRaycastHookAlive() && raycastUsesWin) return true;
            if (IsOtherHookWindowAlive()) return true;
            return IsTrackedExternalAlive();
        }

        void ClearTrackedExternal()
        {
            otherExternalWin = false;
            trackedPid = 0;
            extHwnd = IntPtr.Zero;
            if (extProc != IntPtr.Zero) CloseHandle(extProc);
            extProc = IntPtr.Zero;
        }

        void SetTrackedExternal(bool active, uint pid, IntPtr hwnd)
        {
            if (!active)
            {
                ClearTrackedExternal();
                return;
            }
            if (trackedPid == pid && extProc != IntPtr.Zero && WaitForSingleObject(extProc, 0) == 0x00000102)
            {
                extHwnd = hwnd;
                return;
            }
            ClearTrackedExternal();
            otherExternalWin = true;
            trackedPid = pid;
            extHwnd = hwnd;
            if (pid != 0) extProc = OpenProcess(0x00101000, false, pid);
        }

        void RefreshExternalWin(bool first)
        {
            if (IsRaycastHookAlive())
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                raycastUsesWin = RaycastUsesWinKey(local);
            }
            var procs = RunningProcesses();
            if (procs != null)
            {
                var pids = new HashSet<uint>();
                foreach (string name in BypassProcs)
                    if (procs.TryGetValue(name, out uint remotePid)) pids.Add(remotePid);
                bypassPids = pids;
            }
            bool? other = DetectOtherExternalWinKey(procs, out uint pid, out IntPtr hwnd);
            if (other.HasValue) SetTrackedExternal(other.Value, pid, hwnd);
            bool ext = IsExternalWinActive();
            bool was = externalWinActive;
            externalWinActive = ext;
            if (ext && parked)
            {
                parked = false;
                if (keeper != null && GetForegroundWindow() == keeper.Handle)
                {
                    if (IsWindow(desk)) SetForegroundWindow(desk);
                    keeper.Rest();
                }
            }
            if (!other.HasValue && first && !ext)
            {
                Log.Write("start key: external win shortcut none, using Deskmate Start");
                return;
            }
            if (first || ext != was)
            {
                Log.Write("start key: external win shortcut " + (ext ? "detected, yielding Win" : "none, using Deskmate Start"));
                if (!first && was && !ext)
                {
                    PostThreadMessage(hookId, RehookMsg, IntPtr.Zero, IntPtr.Zero);
                    if (keeper != null && IsDesktop(GetForegroundWindow())) keeper.Later(ParkTimer, 50);
                }
            }
        }

        static Dictionary<string, uint> RunningProcesses()
        {
            IntPtr snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == IntPtr.Zero || snap == (IntPtr)(-1)) return null;
            try
            {
                var map = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
                var pe = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32W)) };
                if (!Process32FirstW(snap, ref pe)) return null;
                do
                {
                    string exe = pe.szExeFile;
                    if (string.IsNullOrEmpty(exe)) continue;
                    if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        exe = exe.Substring(0, exe.Length - 4);
                    if (!map.ContainsKey(exe)) map[exe] = pe.th32ProcessID;
                } while (Process32NextW(snap, ref pe));
                return map;
            }
            catch { return null; }
            finally { CloseHandle(snap); }
        }

        static IntPtr FindProcessWindow(uint pid)
        {
            if (pid == 0) return IntPtr.Zero;
            IntPtr visible = IntPtr.Zero, any = IntPtr.Zero;
            EnumWindows((h, l) =>
            {
                uint wp;
                Native.GetWindowThreadProcessId(h, out wp);
                if (wp != pid || GetWindow(h, 4) != IntPtr.Zero) return true;
                if (ClassOf(h) == "IME") return true;
                if (IsWindowVisible(h)) { visible = h; return false; }
                if (any == IntPtr.Zero) any = h;
                return true;
            }, IntPtr.Zero);
            return visible != IntPtr.Zero ? visible : any;
        }

        static bool HasWinToken(string s)
        {
            return s.IndexOf("Meta", StringComparison.OrdinalIgnoreCase) >= 0
                || s.IndexOf("LeftWin", StringComparison.OrdinalIgnoreCase) >= 0
                || s.IndexOf("RightWin", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static readonly MethodInfo AppDataForPkg = ResolveAppDataForPkg();
        static string cachedPkgFamily, cachedLogFile;
        static DateTime cachedPkgMtime, cachedLogMtime;
        static bool cachedPkgValid, cachedPkgUsesWin, cachedLogValid, cachedLogUsesWin;

        static MethodInfo ResolveAppDataForPkg()
        {
            try
            {
                var t = Type.GetType("Windows.Management.Core.ApplicationDataManager, Windows.Management, ContentType=WindowsRuntime");
                return t != null ? t.GetMethod("CreateForPackageFamily", new[] { typeof(string) }) : null;
            }
            catch { return null; }
        }

        static bool RaycastUsesWinKey(string local)
        {
            string pkgRoot = Path.Combine(local, "Packages");
            if (Directory.Exists(pkgRoot))
            {
                try
                {
                    foreach (var dir in Directory.GetDirectories(pkgRoot, "Raycast.Raycast_*"))
                    {
                        string pkgFamily = Path.GetFileName(dir);
                        string dat = Path.Combine(dir, "Settings", "settings.dat");
                        DateTime mtime = File.Exists(dat) ? File.GetLastWriteTimeUtc(dat) : DateTime.MinValue;
                        if (cachedPkgValid && string.Equals(pkgFamily, cachedPkgFamily, StringComparison.OrdinalIgnoreCase) && mtime == cachedPkgMtime)
                            return cachedPkgUsesWin;

                        if (AppDataForPkg != null)
                        {
                            try
                            {
                                var appData = AppDataForPkg.Invoke(null, new object[] { pkgFamily }) as Windows.Storage.ApplicationData;
                                if (appData != null)
                                {
                                    var values = appData.LocalSettings.Values;
                                    object raw;
                                    string val = null;
                                    if (values.TryGetValue("ActivationHotkey-Production", out raw) && raw != null)
                                        val = raw.ToString();
                                    if (string.IsNullOrEmpty(val))
                                    {
                                        foreach (var kv in values)
                                        {
                                            if (kv.Key != null && kv.Key.StartsWith("ActivationHotkey", StringComparison.Ordinal) && kv.Value != null)
                                            {
                                                val = kv.Value.ToString();
                                                if (!string.IsNullOrEmpty(val)) break;
                                            }
                                        }
                                    }
                                    if (!string.IsNullOrEmpty(val))
                                    {
                                        bool usesWin = HasWinToken(val);
                                        cachedPkgFamily = pkgFamily;
                                        cachedPkgMtime = mtime;
                                        cachedPkgUsesWin = usesWin;
                                        cachedPkgValid = true;
                                        return usesWin;
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }

            string logDir = Path.Combine(local, "Raycast", "Logs");
            if (Directory.Exists(logDir))
            {
                try
                {
                    var files = new DirectoryInfo(logDir).GetFiles("Raycast-Production-*.log");
                    Array.Sort(files, delegate (FileInfo a, FileInfo b) { return b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc); });
                    for (int i = 0; i < files.Length; i++)
                    {
                        if (files[i].Name.EndsWith("-Backend-Fallback.log", StringComparison.OrdinalIgnoreCase)) continue;
                        DateTime mtime = files[i].LastWriteTimeUtc;
                        if (cachedLogValid && string.Equals(files[i].FullName, cachedLogFile, StringComparison.OrdinalIgnoreCase) && mtime == cachedLogMtime)
                            return cachedLogUsesWin;

                        try
                        {
                            using (var fs = new FileStream(files[i].FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            using (var sr = new StreamReader(fs, Encoding.UTF8))
                            {
                                string line, lastBinding = null;
                                while ((line = sr.ReadLine()) != null)
                                {
                                    if (line.IndexOf("[ui-access] Binding 0", StringComparison.Ordinal) >= 0)
                                        lastBinding = line;
                                }
                                if (lastBinding != null)
                                {
                                    bool usesWin = HasWinToken(lastBinding);
                                    cachedLogFile = files[i].FullName;
                                    cachedLogMtime = mtime;
                                    cachedLogUsesWin = usesWin;
                                    cachedLogValid = true;
                                    return usesWin;
                                }
                            }
                        }
                        catch { }
                    }
                }
                catch { }
            }

            return true;
        }

        static bool? DetectOtherExternalWinKey(Dictionary<string, uint> procs, out uint pid, out IntPtr hwnd)
        {
            pid = 0;
            hwnd = IntPtr.Zero;
            try
            {
                if (procs == null) return null;

                string[] shells = { "OpenShellMenu", "StartAllBackCfg", "Start11", "Start11Srv", "EverythingToolbar" };
                for (int i = 0; i < shells.Length; i++)
                {
                    if (procs.TryGetValue(shells[i], out pid))
                    {
                        hwnd = FindProcessWindow(pid);
                        return true;
                    }
                }

                if (procs.TryGetValue("Flow.Launcher", out pid))
                {
                    string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                    string flowCfg = Path.Combine(appData, "FlowLauncher", "Settings", "Settings.json");
                    if (File.Exists(flowCfg))
                    {
                        try
                        {
                            string json = File.ReadAllText(flowCfg);
                            if (json.IndexOf("\"Hotkey\": \"Win\"", StringComparison.OrdinalIgnoreCase) >= 0
                                || json.IndexOf("\"Hotkey\": \"LWin\"", StringComparison.OrdinalIgnoreCase) >= 0
                                || json.IndexOf("\"Hotkey\": \"RWin\"", StringComparison.OrdinalIgnoreCase) >= 0
                                || json.IndexOf("\"Hotkey\":\"Win\"", StringComparison.OrdinalIgnoreCase) >= 0
                                || json.IndexOf("\"Hotkey\":\"LWin\"", StringComparison.OrdinalIgnoreCase) >= 0
                                || json.IndexOf("\"Hotkey\":\"RWin\"", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                hwnd = FindProcessWindow(pid);
                                return true;
                            }
                        }
                        catch { }
                    }
                }

                if (procs.TryGetValue("PowerToys.PowerLauncher", out pid))
                {
                    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    string ptCfg = Path.Combine(local, "Microsoft", "PowerToys", "PowerToys Run", "settings.json");
                    if (File.Exists(ptCfg))
                    {
                        try
                        {
                            string json = File.ReadAllText(ptCfg);
                            int idx = json.IndexOf("\"open_powerlauncher\"", StringComparison.OrdinalIgnoreCase);
                            if (idx >= 0)
                            {
                                string slice = json.Substring(idx, Math.Min(200, json.Length - idx));
                                if (slice.IndexOf("\"win\":true", StringComparison.OrdinalIgnoreCase) >= 0
                                    || slice.IndexOf("\"win\": true", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    hwnd = FindProcessWindow(pid);
                                    return true;
                                }
                            }
                        }
                        catch { }
                    }
                }

                pid = 0;
                return false;
            }
            catch { pid = 0; hwnd = IntPtr.Zero; return null; }
        }
    }
}
