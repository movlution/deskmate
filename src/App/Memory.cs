using System;
using System.Runtime.InteropServices;
using System.Threading;
using WinTimer = Deskmate.Timer;

namespace Deskmate
{
    // Leak guard and one trim at rest
    partial class Island
    {
        [StructLayout(LayoutKind.Sequential)]
        struct MemCounters
        {
            public uint cb, PageFaultCount;
            public UIntPtr PeakWorkingSetSize, WorkingSetSize, QuotaPeakPagedPoolUsage, QuotaPagedPoolUsage, QuotaPeakNonPagedPoolUsage, QuotaNonPagedPoolUsage, PagefileUsage, PeakPagefileUsage, PrivateUsage, PrivateWorkingSetSize, SharedCommitUsage;
        }

        [DllImport("psapi.dll")] static extern bool GetProcessMemoryInfo(IntPtr process, ref MemCounters c, uint size);

        // Floor of the leak line; above it, only growth past the settled size counts
        const double LeakMb = 90;
        const double LeakGrowMb = 60;
        double settledMb;
        const int LeakTrimCooldownSec = 300;
        const int LongIdleSec = 180;
        // Quiet this long after motion, then trim
        const int RestMs = 3000;
        readonly WinTimer trimTimer = new WinTimer { Interval = RestMs };
        DateTime leakCheckUtc;
        DateTime lastLeakTrimUtc;
        bool trimWanted, leakTrimWanted;
        int trimQueued;

        // Private bytes, what the process really holds
        static double PrivateMb()
        {
            var c = new MemCounters { cb = (uint)Marshal.SizeOf(typeof(MemCounters)) };
            if (!GetProcessMemoryInfo(Native.GetCurrentProcess(), ref c, c.cb)) return 0;
            return c.PrivateUsage.ToUInt64() / 1048576.0;
        }

        // Per minute: collect past leak line
        void MemoryWatch()
        {
            if ((DateTime.UtcNow - leakCheckUtc).TotalSeconds < 60) return;
            leakCheckUtc = DateTime.UtcNow;
            double mb = PrivateMb();
            double baseline = Volatile.Read(ref settledMb);
            if (baseline == 0 && mb > 0) Volatile.Write(ref settledMb, mb);
            if (baseline > 0 && mb > Math.Max(LeakMb, baseline + LeakGrowMb))
            {
                if ((DateTime.UtcNow - lastLeakTrimUtc).TotalSeconds < LeakTrimCooldownSec) return;
                lastLeakTrimUtc = DateTime.UtcNow;
                leakTrimWanted = true;
                Log.Write("memory " + mb.ToString("0") + " MB private, trim scheduled");
                TrimSoon();
                return;
            }
            if (!animating && !expanded && current != View.Panel && !PrompterOn && dragId == null &&
                (DateTime.UtcNow - lastMotionUtc).TotalSeconds >= LongIdleSec && IdleSeconds() >= LongIdleSec &&
                WorkingSetMb() > Volatile.Read(ref trimmedMb) + DriftMb) Trim(false, true);
        }

        // Working set grown this much since a trim
        const double DriftMb = 6;
        double trimmedMb;

        static double WorkingSetMb()
        {
            var c = new MemCounters { cb = (uint)Marshal.SizeOf(typeof(MemCounters)) };
            if (!GetProcessMemoryInfo(Native.GetCurrentProcess(), ref c, c.cb)) return 0;
            return c.WorkingSetSize.ToUInt64() / 1048576.0;
        }

        // Big view gone: trim once it rests
        void TrimSoon()
        {
            trimWanted = true;
            RestTimer();
        }

        // Motion ended: restart the rest countdown
        void RestTimer()
        {
            if (!trimWanted && !canvasHeld) return;
            trimTimer.Stop();
            trimTimer.Start();
        }

        void TrimAtRest()
        {
            // Busy again: wait for the next rest
            if ((!trimWanted && !canvasHeld) || animating || expanded || current == View.Panel || PrompterOn || dragId != null) return;
            if ((DateTime.UtcNow - lastMotionUtc).TotalMilliseconds < RestMs - 100) { RestTimer(); return; }
            // Releasing a held canvas alone never forces a collection
            ReleaseHeldCanvas();
            if (!trimWanted || animating) return;
            if (!Trim(leakTrimWanted) && leakTrimWanted) { RestTimer(); return; }
            trimWanted = false;
            leakTrimWanted = false;
        }

        bool Trim(bool leak, bool longIdle = false)
        {
            if (Interlocked.CompareExchange(ref trimQueued, 1, 0) != 0) return false;
            bool log = fpsLog;
            if (ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    double t0 = clock.Elapsed.TotalMilliseconds;
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                    double mb = leak ? PrivateMb() : 0;
                    if ((leak && mb > Math.Max(LeakMb, Volatile.Read(ref settledMb) + LeakGrowMb)) ||
                        (longIdle && IdleSeconds() >= LongIdleSec))
                    {
                        Native.SetProcessWorkingSetSize(Native.GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
                        Volatile.Write(ref trimmedMb, WorkingSetMb());
                        if (leak) Volatile.Write(ref settledMb, mb);
                    }
                    if (log) Log.Write("trim " + (clock.Elapsed.TotalMilliseconds - t0).ToString("0.0") + "ms");
                }
                finally { Interlocked.Exchange(ref trimQueued, 0); }
            })) return true;
            Interlocked.Exchange(ref trimQueued, 0);
            return false;
        }
    }
}
