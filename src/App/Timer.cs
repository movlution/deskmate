using System;
using System.Collections.Generic;

using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Deskmate
{
    // Drop-in for the WinForms Timer, which destroys its hidden window on every Stop and builds a
    // new one on Start (about 2 ms each). Deskmate stops and restarts timers on every animation
    // frame, so here all timers of a thread share one message-only window and Stop only kills
    // the timer. Inside namespace Deskmate a plain `Timer` resolves to this class.
    sealed class Timer : IDisposable
    {
        int interval = 100;
        bool enabled;
        TimerHost host;
        readonly UIntPtr id = (UIntPtr)(uint)Interlocked.Increment(ref lastId);
        static int lastId;

        public event EventHandler Tick;
        public object Tag { get; set; }

        public int Interval
        {
            get { return interval; }
            set
            {
                if (value < 1) throw new ArgumentOutOfRangeException("value", "Interval must be at least 1");
                if (interval == value) return;
                interval = value;
                if (enabled) Arm();
            }
        }

        public bool Enabled
        {
            get { return enabled; }
            set
            {
                if (enabled == value) return;
                enabled = value;
                if (value) Arm();
                else if (host != null) host.Kill(this);
            }
        }

        public void Start() { Enabled = true; }
        public void Stop() { Enabled = false; }

        void Arm()
        {
            // A timer belongs to the thread that starts it, like the WinForms one
            var here = TimerHost.Current;
            if (host != null && host != here) host.Kill(this);
            host = here;
            host.Set(this);
        }

        internal UIntPtr Id { get { return id; } }

        internal void Fire()
        {
            if (!enabled) return;
            var h = Tick;
            if (h == null) return;
            try { h(this, EventArgs.Empty); }
            catch (Exception ex) { Application.OnThreadException(ex); }
        }

        public void Dispose()
        {
            Enabled = false;
            Tick = null;
        }

        sealed class TimerHost : NativeWindow
        {
            [ThreadStatic] static TimerHost current;
            readonly Dictionary<UIntPtr, Timer> live = new Dictionary<UIntPtr, Timer>();
            readonly int threadId = Environment.CurrentManagedThreadId;

            [DllImport("user32.dll")] static extern UIntPtr SetTimer(IntPtr hwnd, UIntPtr id, uint ms, IntPtr proc);
            [DllImport("user32.dll")] static extern bool KillTimer(IntPtr hwnd, UIntPtr id);
            [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int msg, UIntPtr w, IntPtr l);
            const int WM_TIMER = 0x0113, WM_KILL = 0x8000 + 0x51;

            public static TimerHost Current
            {
                get
                {
                    if (current == null || current.Handle == IntPtr.Zero)
                    {
                        current = new TimerHost();
                        // HWND_MESSAGE: never shown, never enumerated
                        current.CreateHandle(new CreateParams { Parent = (IntPtr)(-3) });
                    }
                    return current;
                }
            }

            public void Set(Timer t)
            {
                live[t.Id] = t;
                SetTimer(Handle, t.Id, (uint)t.Interval, IntPtr.Zero);
            }

            public void Kill(Timer t)
            {
                if (Environment.CurrentManagedThreadId != threadId)
                {
                    // Only the owning thread may kill its timers; Fire also checks Enabled
                    PostMessage(Handle, WM_KILL, t.Id, IntPtr.Zero);
                    return;
                }
                if (live.Remove(t.Id)) KillTimer(Handle, t.Id);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == WM_TIMER)
                {
                    var key = (UIntPtr)(ulong)m.WParam.ToInt64();
                    Timer t;
                    if (live.TryGetValue(key, out t)) t.Fire();
                    else KillTimer(Handle, key);
                    return;
                }
                if (m.Msg == WM_KILL)
                {
                    var key = (UIntPtr)(ulong)m.WParam.ToInt64();
                    Timer t;
                    if (live.TryGetValue(key, out t) && !t.Enabled) { live.Remove(key); KillTimer(Handle, key); }
                    return;
                }
                base.WndProc(ref m);
            }
        }
    }
}
