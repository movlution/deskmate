using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Deskmate
{
    partial class Island
    {
        // The shared driver follows VSync while frames are requested and blocks at 0% CPU while idle.
        sealed class DockPacer
        {
            [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

            static readonly object gate = new object();
            static readonly List<DockPacer> active = new List<DockPacer>();
            static readonly AutoResetEvent wake = new AutoResetEvent(false);
            static readonly Stopwatch clock = Stopwatch.StartNew();
            static Thread driver;

            readonly IntPtr hwnd;
            readonly int msg;
            double minimumFrameMs;
            double last = -100;
            volatile bool run = true, want;
            int posted;

            // Callers that know nothing changes for a while (a pet a pixel away) can ask for fewer frames
            public double MinimumFrameMs
            {
                get { return Volatile.Read(ref minimumFrameMs); }
                set { Volatile.Write(ref minimumFrameMs, value); }
            }

            public static void EnsureStarted()
            {
                lock (gate)
                {
                    if (driver != null) return;
                    driver = new Thread(SharedLoop) { IsBackground = true, Name = "dock frames" };
                    driver.Start();
                }
            }

            // The default minimum interval caps delivery at roughly 180 frames per second.
            public DockPacer(IntPtr hwnd, int msg, double minimumFrameMs = 5.5)
            {
                this.hwnd = hwnd;
                this.msg = msg;
                this.minimumFrameMs = minimumFrameMs;
                lock (gate)
                {
                    active.Add(this);
                    if (driver == null)
                    {
                        driver = new Thread(SharedLoop) { IsBackground = true, Name = "dock frames" };
                        driver.Start();
                    }
                }
            }

            // True when frames were idle until now
            public bool Want()
            {
                bool idle = !want;
                want = true;
                wake.Set();
                return idle;
            }

            public void Done(bool more)
            {
                if (!more) want = false;
                Interlocked.Exchange(ref posted, 0);
            }

            public void Stop()
            {
                run = false;
                want = false;
                lock (gate) active.Remove(this);
            }

            static void SharedLoop()
            {
                var snapshot = new List<DockPacer>(8);
                while (true)
                {
                    bool anyWant = false;
                    lock (gate)
                    {
                        for (int i = 0; i < active.Count; i++)
                        {
                            var p = active[i];
                            if (p.run && p.want) { anyWant = true; break; }
                        }
                    }
                    if (!anyWant)
                    {
                        snapshot.Clear();
                        wake.WaitOne();
                        continue;
                    }
                    if (Native.DwmFlush() != 0) Thread.Sleep(15);
                    double now = clock.Elapsed.TotalMilliseconds;
                    snapshot.Clear();
                    lock (gate)
                    {
                        for (int i = 0; i < active.Count; i++)
                        {
                            var p = active[i];
                            if (p.run && p.want) snapshot.Add(p);
                        }
                    }
                    for (int i = 0; i < snapshot.Count; i++)
                    {
                        var p = snapshot[i];
                        if (!p.run || !p.want) continue;
                        if (now - p.last < p.MinimumFrameMs) continue;
                        if (Interlocked.CompareExchange(ref p.posted, 1, 0) != 0) continue;
                        p.last = now;
                        if (!PostMessage(p.hwnd, p.msg, IntPtr.Zero, IntPtr.Zero))
                            Interlocked.Exchange(ref p.posted, 0);
                    }
                }
            }
        }
    }
}
