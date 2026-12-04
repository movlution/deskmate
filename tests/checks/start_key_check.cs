using System;
using System.Reflection;

namespace Deskmate
{
    public static class StartKeyCheck
    {
        const uint LeftWin = 0x5B, RightWin = 0x5C, Escape = 0x1B;

        static void Step(StartKey.WinGesture keys, uint vk, bool down, bool consume = false,
            uint action = 0, bool mask = false, bool bypass = false, bool ctrl = false,
            bool modifier = false, bool mouse = false)
        {
            bool eaten = keys.Handle(vk, down, bypass, ctrl, modifier, mouse, out uint actual, out bool masked);
            if (eaten != consume || actual != action || masked != mask)
                throw new InvalidOperationException($"VK {vk:X} {(down ? "down" : "up")}: consumed={eaten}, action={actual:X}, mask={masked}");
        }

        static void CheckReleaseBatch(string field, uint win)
        {
            var batch = (Array)typeof(StartKey).GetField(field, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            var vk = new uint[] { 0xE8, 0xE8, win };
            var flags = new uint[] { 0, 2, 3 };
            if (batch.Length != vk.Length) throw new InvalidOperationException("The mask and Win release must use one input batch.");
            for (int i = 0; i < batch.Length; i++)
            {
                var input = batch.GetValue(i);
                var key = input.GetType().GetField("ki").GetValue(input);
                if ((ushort)key.GetType().GetField("wVk").GetValue(key) != vk[i] ||
                    (uint)key.GetType().GetField("dwFlags").GetValue(key) != flags[i] ||
                    (IntPtr)key.GetType().GetField("dwExtraInfo").GetValue(key) == IntPtr.Zero)
                    throw new InvalidOperationException("The marked mask down/up must come before the matching marked Win-up.");
            }
        }

        public static string Run()
        {
            var keys = new StartKey.WinGesture();
            for (int i = 0; i < 12; i++)
            {
                uint win = i % 2 == 0 ? LeftWin : RightWin;
                Step(keys, win, true);
                Step(keys, win, true);
                Step(keys, win, false, action: Escape, mask: true);
                Step(keys, win, false);
            }

            Step(keys, LeftWin, true);
            Step(keys, RightWin, true);
            Step(keys, LeftWin, false, mask: true);
            Step(keys, RightWin, false, mask: true);

            foreach (char letter in "SANWXT")
            {
                Step(keys, LeftWin, true);
                Step(keys, letter, true, consume: true, action: letter);
                Step(keys, letter, true, consume: true);
                Step(keys, LeftWin, false, mask: true);
                Step(keys, letter, false, consume: true);
            }

            Step(keys, LeftWin, true);
            Step(keys, 'S', true, consume: true, action: 'S');
            Step(keys, 'A', true, consume: true, action: 'A');
            Step(keys, 'S', false, consume: true);
            Step(keys, LeftWin, false, mask: true);
            Step(keys, 'A', false, consume: true);

            foreach (uint system in new uint[] { 'E', 'D', 'R', 'L', 0x09 })
            {
                Step(keys, LeftWin, true);
                Step(keys, system, true);
                Step(keys, system, false);
                Step(keys, LeftWin, false);
            }
            Step(keys, LeftWin, true);
            Step(keys, 0x10, true);
            Step(keys, 'S', true, modifier: true);
            Step(keys, 'S', false);
            Step(keys, 0x10, false);
            Step(keys, LeftWin, false);
            Step(keys, LeftWin, true);
            Step(keys, LeftWin, false, mouse: true);

            Step(keys, LeftWin, true);
            Step(keys, 'L', true);
            keys.SyncWinKeys(false, false);
            Step(keys, RightWin, true);
            Step(keys, RightWin, false, action: Escape, mask: true);

            Step(keys, Escape, true, consume: true, action: Escape, ctrl: true);
            Step(keys, Escape, true, consume: true, ctrl: true);
            Step(keys, Escape, false, consume: true);
            Step(keys, Escape, true, ctrl: true, modifier: true);
            Step(keys, Escape, false);
            Step(keys, Escape, true, bypass: true, ctrl: true);
            Step(keys, Escape, false);
            Step(keys, RightWin, true, bypass: true);
            Step(keys, 'S', true);
            Step(keys, 'S', false);
            Step(keys, RightWin, false);
            Step(keys, RightWin, true, bypass: true);
            Step(keys, RightWin, false);
            Step(keys, RightWin, true);
            Step(keys, RightWin, false, action: Escape, mask: true);

            var releases = new StartKey.OwnedReleases();
            releases.Remember(uint.MaxValue - 5);
            releases.Remember(30);
            if (!releases.Includes(10) || !releases.Includes(31) || releases.Includes(531) ||
                releases.Includes(uint.MaxValue - 6) || new StartKey.OwnedReleases().Includes(0))
                throw new InvalidOperationException("Shell events must match an earlier owned release across rapid taps and tick wraparound.");

            CheckReleaseBatch("LeftRelease", LeftWin);
            CheckReleaseBatch("RightRelease", RightWin);
            return "Start key: rapid taps, repeats, both Win keys, missed release, custom/system chords, bypass, mask batches and shell event matching";
        }
    }
}
