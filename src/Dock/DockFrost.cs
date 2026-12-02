using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Deskmate
{
    partial class Island
    {
        // One frame per vsync, at most ~60 a second, only while asked
        sealed class DockPacer
        {
            [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

            readonly IntPtr hwnd;
            readonly int msg;
            double minimumFrameMs;
            readonly AutoResetEvent wake = new AutoResetEvent(false);
            volatile bool run = true, want;
            int posted;

            // Callers that know nothing changes for a while (a pet a pixel away) can ask for fewer frames
            public double MinimumFrameMs
            {
                get { return Volatile.Read(ref minimumFrameMs); }
                set { Volatile.Write(ref minimumFrameMs, value); }
            }

            public DockPacer(IntPtr hwnd, int msg, double minimumFrameMs = 5.5)
            {
                this.hwnd = hwnd;
                this.msg = msg;
                this.minimumFrameMs = minimumFrameMs;
                var loop = new Thread(Loop) { IsBackground = true, Name = "dock frames" };
                // Thread.Start waits for the thread to be scheduled, which stalls a card that is opening under load
                ThreadPool.QueueUserWorkItem(delegate { loop.Start(); });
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
                wake.Set();
            }

            void Loop()
            {
                var sw = Stopwatch.StartNew();
                double last = -100;
                while (run)
                {
                    if (!want) { wake.WaitOne(); continue; }
                    if (Native.DwmFlush() != 0) Thread.Sleep(15);
                    if (!run || !want) continue;
                    double now = sw.Elapsed.TotalMilliseconds;
                    if (now - last < MinimumFrameMs) continue;
                    if (Interlocked.CompareExchange(ref posted, 1, 0) != 0) continue;
                    last = now;
                    if (!PostMessage(hwnd, msg, IntPtr.Zero, IntPtr.Zero)) Interlocked.Exchange(ref posted, 0);
                }
            }
        }
    }
}
