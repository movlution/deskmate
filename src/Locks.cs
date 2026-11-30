using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Deskmate
{
    // Lock keys, read without a keyboard hook
    partial class Island
    {
        [DllImport("user32.dll")] static extern short GetKeyState(int vk);
        [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
        [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int n, IntPtr[] list);

        Timer locksTimer, locksSoon;
        bool capsOn, numOn, scrollOn, locksRead, capsPref = true;

        // Keystrokes arrive as raw input, so lock keys, the input language and Alt+Tab are read
        // when a key moves instead of polled 8 and 16 times a second while nothing happens.
        bool rawKeys;
        IntPtr rawBuf;

        [StructLayout(LayoutKind.Sequential)]
        struct RawInputDevice { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, uint size);
        [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint headerSize);

        void StartLocks()
        {
            locksTimer = new Timer { Interval = 120 };
            locksTimer.Tick += delegate { ReadLocks(); };
            locksSoon = new Timer { Interval = 60 };
            locksSoon.Tick += delegate { locksSoon.Stop(); ReadLocks(); };
            rawKeys = WatchKeys();
            // Only a fallback now: the on-screen keyboard, or a language picked with the mouse
            if (rawKeys) locksTimer.Interval = 1500;
            locksTimer.Start();
        }

        bool WatchKeys()
        {
            try
            {
                // RIDEV_INPUTSINK: keystrokes while another window has focus too
                var keyboard = new RawInputDevice { UsagePage = 1, Usage = 6, Flags = 0x100, Target = Handle };
                if (!RegisterRawInputDevices(new[] { keyboard }, 1, (uint)Marshal.SizeOf(typeof(RawInputDevice))))
                {
                    Log.Write("raw keys: " + Marshal.GetLastWin32Error());
                    return false;
                }
                if (rawBuf == IntPtr.Zero) rawBuf = Marshal.AllocHGlobal(64);
                return true;
            }
            catch (Exception ex) { Log.Write("raw keys: " + ex.Message); return false; }
        }

        // WM_INPUT. Reads only the key and whether it went up; nothing about what was typed is kept.
        void OnRawKey(IntPtr input)
        {
            if (rawBuf == IntPtr.Zero || IsDisposed) return;
            int header = 8 + 2 * IntPtr.Size;
            uint size = 64;
            if (GetRawInputData(input, 0x10000003, rawBuf, ref size, (uint)header) == uint.MaxValue) return;
            if (Marshal.ReadInt32(rawBuf) != 1) return; // RIM_TYPEKEYBOARD
            int flags = Marshal.ReadInt16(rawBuf, header + 2) & 0xFFFF;
            int vk = Marshal.ReadInt16(rawBuf, header + 6) & 0xFFFF;
            bool up = (flags & 1) != 0;
            // Lock state and the layout settle in the front app a moment after the key
            if (up) { locksSoon.Stop(); locksSoon.Start(); }
            OnSwitchKey(vk, up);
        }

        static bool Toggled(int vk) { return (GetKeyState(vk) & 1) != 0; }

        void ReadLocks()
        {
            // Asleep: resync quietly on wake
            if (dormant) { locksRead = false; return; }
            bool caps = Toggled(0x14), num = Toggled(0x90), scroll = Toggled(0x91);
            bool pref = settings.GetBool("keys.caps", true), others = settings.GetBool("keys.num", false);
            if (!locksRead || pref != capsPref)
            {
                capsOn = caps; numOn = num; scrollOn = scroll; capsPref = pref; locksRead = true;
                Kick();
                return;
            }
            if (caps != capsOn)
            {
                capsOn = caps;
                if (pref) ShowLock("Caps Lock", "A", caps);
                Kick();
            }
            if (num != numOn) { numOn = num; if (others) ShowLock("Num Lock", "1", num); }
            if (scroll != scrollOn) { scrollOn = scroll; if (others) ShowLock("Scroll Lock", "S", scroll); }
            ReadLayout();
        }

        // Input language of the front window
        IntPtr layoutWin, layoutNow;
        int layoutsCheckedTick;
        bool manyLayouts;
        readonly Dictionary<long, string[]> layoutNames = new Dictionary<long, string[]>();

        void ReadLayout()
        {
            if (Environment.TickCount - layoutsCheckedTick > 60000 || layoutsCheckedTick == 0)
            {
                layoutsCheckedTick = Environment.TickCount;
                manyLayouts = GetKeyboardLayoutList(0, null) > 1;
            }
            if (!manyLayouts || !settings.GetBool("keys.lang", true)) return;
            IntPtr win = Native.GetForegroundWindow();
            IntPtr hkl = GetKeyboardLayout(Native.GetWindowThreadProcessId(win, IntPtr.Zero));
            if (hkl == IntPtr.Zero) return;
            // Switching windows isn't a change
            bool same = win == layoutWin;
            layoutWin = win;
            if (hkl == layoutNow) return;
            bool first = layoutNow == IntPtr.Zero;
            layoutNow = hkl;
            if (first || !same) return;
            var name = LayoutName(hkl);
            var t = ShowToast(View.Locks, 1.6, 1, false, true);
            if (t == null) return;
            t.Title = name[1];
            t.Detail = name[0];
            t.Flag = true;
            t.Data = name;
        }

        // Code like EN, plus language name
        string[] LayoutName(IntPtr hkl)
        {
            long key = hkl.ToInt64();
            string[] n;
            if (layoutNames.TryGetValue(key, out n)) return n;
            int lang = (int)(key & 0xFFFF);
            try
            {
                var c = new CultureInfo(lang);
                string title = c.NativeName;
                int paren = title.IndexOf(" (");
                if (paren > 0) title = title.Substring(0, paren);
                if (title.Length > 0) title = char.ToUpper(title[0], c) + title.Substring(1);
                n = new[] { c.TwoLetterISOLanguageName.ToUpperInvariant(), title };
            }
            catch (Exception) { n = new[] { "?", lang.ToString("X4") }; }
            layoutNames[key] = n;
            return n;
        }

        // Lasting cue only while Caps is on
        bool CapsShown { get { return capsOn && capsPref; } }
        // Num Lock marker only if its HUD is on
        bool NumShown { get { return numOn && settings.GetBool("keys.num", false); } }
        bool LockShown { get { return CapsShown || NumShown; } }
        int LockMarks { get { return (CapsShown ? 1 : 0) + (NumShown ? 1 : 0); } }

        void ShowLock(string name, string cap, bool on)
        {
            var t = ShowToast(View.Locks, 1.6, 1, false, true);
            if (t == null) return;
            t.Title = name;
            t.Detail = cap;
            t.Flag = on;
        }

        string LockState()
        {
            if (toast == null) return "";
            if (toast.Data is string[]) return Lang.T("bahasa input");
            return toast.Flag ? Lang.T("nyala") : Lang.T("mati");
        }

        float LocksWidth()
        {
            if (toast == null || p.G == null) return 200;
            return Clamp(p.Measure(toast.Title, Ink.Semi(13.5f)) + 14 + p.Measure(LockState(), Ink.Text(12.5f)) + 70 + (toast.Detail.Length > 1 ? 8 : 0), 170, 340);
        }

        void DrawLocks(float w, float h)
        {
            if (toast == null) return;
            float cy = h / 2;
            float half = toast.Detail.Length > 1 ? 13f : 9f;
            var semi = Ink.Semi(13.5f);
            float x = CenterStart(w, half * 2 + 11, toast.Title, semi, LockState(), Ink.Text(12.5f), 120);
            Keycap(x + half, cy, 9f, toast.Detail, toast.Flag);
            x += half * 2 + 11;
            p.Text(toast.Title, semi, p.T.Text, x, cy, w - x - 16, StringAlignment.Near);
            float dx = x + p.Measure(toast.Title, semi) + 14;
            p.Text(LockState(), Ink.Text(12.5f), p.T.Sub, dx, cy, w - dx - 8, StringAlignment.Near);
        }

        // Keycap: filled while locked on
        void Keycap(float cx, float cy, float r, string label, bool on)
        {
            float half = label.Length > 1 ? r * 1.45f : r;
            var box = new RectangleF(cx - half, cy - r, half * 2, r * 2);
            var font = Ink.Semi(label.Length > 1 ? r * 1.0f : r * 1.15f);
            if (on)
            {
                p.FillRound(box, r * 0.45f, p.T.Text);
                p.TextCenter(label, font, p.T.Bg, cx, cy);
            }
            else
            {
                p.StrokeRound(box, r * 0.45f, p.T.Sub, 1.3f);
                p.TextCenter(label, font, p.T.Sub, cx, cy);
            }
        }
    }
}
