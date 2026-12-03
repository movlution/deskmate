using System;
using System.Collections.Generic;

namespace Deskmate
{
    // Milestones from fake stats: right done and progress states, one unlock each, and a backfill that raises nothing
    public static class MilestoneCheck
    {
        static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        static MilestoneRow Row(List<MilestoneRow> rows, string id)
        {
            return rows.Find(r => r.Def.Id == id);
        }

        public static string Run()
        {
            Assert(Milestones.All.Length <= 8, "At most 8 milestones");
            var ids = new HashSet<string>();
            foreach (var m in Milestones.All) Assert(ids.Add(m.Id), "Duplicate id " + m.Id);

            // Nothing yet: all locked at zero
            var dates = new Dictionary<string, string>();
            var none = new MilestoneStats();
            Assert(Milestones.Evaluate(none, dates, "2026-11-29", false).Count == 0, "Empty stats unlock nothing");
            foreach (var r in Milestones.Rows(none, dates)) Assert(!r.Done && r.Progress == 0, r.Def.Id + " must start locked at 0");

            // Real progress
            var s = new MilestoneStats { TasksDone = 3, FocusMin = 25, Streak = 2, StreakNow = 2, Level = 4, AgentDone = 0 };
            var fresh = Milestones.Evaluate(s, dates, "2026-11-29", false);
            var got = new List<string>();
            foreach (var m in fresh) got.Add(m.Id);
            got.Sort();
            Assert(string.Join(",", got.ToArray()) == "focus1,task1", "Only the first task and first focus session: " + string.Join(",", got.ToArray()));
            var rows = Milestones.Rows(s, dates);
            Assert(Row(rows, "task1").Done && Row(rows, "task1").Date == "2026-11-29", "task1 keeps the date it was reached");
            Assert(!Row(rows, "task10").Done && Row(rows, "task10").Progress == 3, "task10 shows 3 of 10");
            Assert(Row(rows, "streak3").Progress == 2 && !Row(rows, "streak3").Done, "streak3 shows 2 of 3");
            Assert(Row(rows, "level5").Progress == 4 && !Row(rows, "level5").Done, "level5 shows 4 of 5");
            Assert(Row(rows, "agent1").Progress == 0, "agent1 shows 0 of 1");

            // One unlock each, and the date never moves
            Assert(Milestones.Evaluate(s, dates, "2026-12-01", false).Count == 0, "Reached milestones unlock only once");
            Assert(dates["task1"] == "2026-11-29", "The reached date must not change");

            // A lapsed streak: reached stays done, a locked one is not shown as alive
            var lapsed = new MilestoneStats { Streak = 5, StreakNow = 0 };
            var d2 = new Dictionary<string, string>();
            var lapsedFresh = Milestones.Evaluate(lapsed, d2, "2026-11-29", false);
            Assert(lapsedFresh.Exists(m => m.Id == "streak3") && !lapsedFresh.Exists(m => m.Id == "streak7"), "A streak of 5 once reached 3 but not 7");
            var lapsedRows = Milestones.Rows(lapsed, d2);
            Assert(Row(lapsedRows, "streak7").Progress == 0, "A lapsed streak is not shown as progress");

            // Progress never reads past the goal
            var big = new MilestoneStats { TasksDone = 99, Level = 20, Streak = 30, StreakNow = 30, FocusMin = 900, AgentDone = 4 };
            var d3 = new Dictionary<string, string>();
            Milestones.Evaluate(big, d3, "2026-11-29", false);
            foreach (var r in Milestones.Rows(big, d3)) Assert(r.Done && r.Progress == r.Def.Goal, r.Def.Id + " must be done at exactly its goal");

            // Backfill: everything true is recorded as before, and no toast is raised
            var d4 = new Dictionary<string, string>();
            var silent = Milestones.Evaluate(big, d4, "2026-11-29", true);
            Assert(silent.Count == 0, "Backfill must raise no toast");
            Assert(d4.Count == Milestones.All.Length, "Backfill must record every milestone already true");
            foreach (var kv in d4) Assert(kv.Value == Milestones.Before, kv.Key + " must be recorded as before");
            Assert(Milestones.Evaluate(big, d4, "2026-11-30", false).Count == 0, "Nothing is raised after a backfill");
            Assert(Milestones.StateOf(Row(Milestones.Rows(big, d4), "task1")) == Lang.T("Sudah tercapai"), "A backfilled row says it was already reached");

            // Backfill leaves later progress to unlock normally
            var d5 = new Dictionary<string, string>();
            Milestones.Evaluate(new MilestoneStats { TasksDone = 1 }, d5, "2026-11-29", true);
            var later = Milestones.Evaluate(new MilestoneStats { TasksDone = 10 }, d5, "2026-12-02", false);
            Assert(later.Count == 1 && later[0].Id == "task10", "Only the new milestone unlocks after a backfill");
            Assert(d5["task1"] == Milestones.Before && d5["task10"] == "2026-12-02", "Backfilled and new dates stay apart");

            return "milestone check passed: " + Milestones.All.Length + " milestones, one unlock each, backfill silent";
        }
    }
}
