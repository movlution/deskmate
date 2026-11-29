using System;
using System.Collections.Generic;
using System.Globalization;

namespace Deskmate
{
    enum MilestoneKind { Tasks, Focus, Streak, Level, Agent }

    sealed class Milestone
    {
        public string Id, Title, Detail;
        public MilestoneKind Kind;
        public int Goal;
    }

    // Stats the milestones read; every field is a persisted value, nothing is estimated
    struct MilestoneStats
    {
        public int TasksDone, FocusMin, Level, AgentDone;
        // Streak as last saved, and the same only while it is still alive today or yesterday
        public int Streak, StreakNow;
    }

    sealed class MilestoneRow
    {
        public Milestone Def;
        public bool Done;
        public int Progress;
        // yyyy-MM-dd, or Milestones.Before when it was already true before milestones existed
        public string Date;
    }

    static class Milestones
    {
        public const string Before = "lama";

        // Source Indonesian strings; Lang.T renders them
        public static readonly Milestone[] All =
        {
            new Milestone { Id = "task1", Title = "Tugas pertama selesai", Detail = "{0} dari {1} tugas", Kind = MilestoneKind.Tasks, Goal = 1 },
            new Milestone { Id = "task10", Title = "10 tugas selesai", Detail = "{0} dari {1} tugas", Kind = MilestoneKind.Tasks, Goal = 10 },
            new Milestone { Id = "focus1", Title = "Sesi fokus pertama", Detail = "{0} dari {1} sesi", Kind = MilestoneKind.Focus, Goal = 1 },
            new Milestone { Id = "streak3", Title = "Fokus 3 hari beruntun", Detail = "{0} dari {1} hari", Kind = MilestoneKind.Streak, Goal = 3 },
            new Milestone { Id = "streak7", Title = "Fokus 7 hari beruntun", Detail = "{0} dari {1} hari", Kind = MilestoneKind.Streak, Goal = 7 },
            new Milestone { Id = "level5", Title = "Level 5", Detail = "Level {0} dari {1}", Kind = MilestoneKind.Level, Goal = 5 },
            new Milestone { Id = "level10", Title = "Level 10", Detail = "Level {0} dari {1}", Kind = MilestoneKind.Level, Goal = 10 },
            new Milestone { Id = "agent1", Title = "Agen pertama selesai", Detail = "{0} dari {1} kali agen selesai", Kind = MilestoneKind.Agent, Goal = 1 },
        };

        // What decides the unlock. A streak that lapsed still counts: it was reached
        static int Reached(Milestone m, MilestoneStats s)
        {
            switch (m.Kind)
            {
                case MilestoneKind.Tasks: return s.TasksDone;
                case MilestoneKind.Focus: return s.FocusMin > 0 ? 1 : 0;
                case MilestoneKind.Streak: return s.Streak;
                case MilestoneKind.Level: return s.Level;
                default: return s.AgentDone;
            }
        }

        // What the row shows while locked; a lapsed streak is not shown as alive
        static int Shown(Milestone m, MilestoneStats s)
        {
            return m.Kind == MilestoneKind.Streak ? s.StreakNow : Reached(m, s);
        }

        // Records every milestone the stats now reach and returns the ones reached just now.
        // A backfill records them as Before and returns none, so old progress never raises a toast.
        public static List<Milestone> Evaluate(MilestoneStats s, Dictionary<string, string> dates, string today, bool backfill)
        {
            var fresh = new List<Milestone>();
            foreach (var m in All)
            {
                if (dates.ContainsKey(m.Id) || Reached(m, s) < m.Goal) continue;
                dates[m.Id] = backfill ? Before : today;
                if (!backfill) fresh.Add(m);
            }
            return fresh;
        }

        public static List<MilestoneRow> Rows(MilestoneStats s, Dictionary<string, string> dates)
        {
            var rows = new List<MilestoneRow>();
            foreach (var m in All)
            {
                string date;
                bool done = dates.TryGetValue(m.Id, out date);
                rows.Add(new MilestoneRow { Def = m, Done = done, Date = done ? date : "", Progress = done ? m.Goal : Math.Min(m.Goal, Shown(m, s)) });
            }
            return rows;
        }

        public static string DetailOf(MilestoneRow r)
        {
            return Lang.F(r.Def.Detail, r.Progress, r.Def.Goal);
        }

        public static string TitleOf(Milestone m) { return Lang.T(m.Title); }

        // "12 Nov 2026", or a note for what was true before milestones existed
        public static string StateOf(MilestoneRow r)
        {
            if (!r.Done) return Lang.T("Terkunci");
            DateTime at;
            if (r.Date == Before || !DateTime.TryParseExact(r.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out at))
                return Lang.T("Sudah tercapai");
            return Lang.F("Tercapai {0}", at.ToString("d MMM yyyy", Fmt.Id));
        }
    }

    partial class Island
    {
        readonly Dictionary<string, string> milestoneDates = new Dictionary<string, string>();
        bool milestonesLoaded;
        readonly List<Milestone> milestonePending = new List<Milestone>();
        DateTime milestonePendingUtc = DateTime.MinValue;

        MilestoneStats MilestoneNow()
        {
            int streak = FocusStreakDays;
            DateTime last;
            bool alive = DateTime.TryParseExact(focusLastDate ?? "", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out last) && (DateTime.Today - last.Date).TotalDays <= 1;
            return new MilestoneStats
            {
                TasksDone = FocusTasksDone,
                FocusMin = FocusTotalMin,
                Streak = streak,
                StreakNow = alive ? streak : 0,
                Level = ComboLevel,
                AgentDone = Math.Max(0, settings.GetInt("agent.done", 0)),
            };
        }

        void SaveMilestones()
        {
            foreach (var kv in milestoneDates) settings.Set("ach." + kv.Key, kv.Value);
            settings.Set("ach.init", "1");
            settings.Save();
        }

        // First run: what is already true is recorded quietly
        void LoadMilestones()
        {
            if (milestonesLoaded) return;
            milestonesLoaded = true;
            foreach (var m in Milestones.All)
            {
                string v = settings.Get("ach." + m.Id, "");
                if (!string.IsNullOrEmpty(v)) milestoneDates[m.Id] = v;
            }
            if (settings.Has("ach.init")) return;
            Milestones.Evaluate(MilestoneNow(), milestoneDates, DateTime.Now.ToString("yyyy-MM-dd"), true);
            SaveMilestones();
        }

        internal List<MilestoneRow> MilestoneRows()
        {
            LoadMilestones();
            MilestoneUnlock();
            return Milestones.Rows(MilestoneNow(), milestoneDates);
        }

        // Counted where an agent run ends well; no existing stat holds it
        void CountAgentDone()
        {
            settings.Set("agent.done", (Math.Max(0, settings.GetInt("agent.done", 0)) + 1).ToString(CultureInfo.InvariantCulture));
            settings.SaveDeferred();
        }

        // Records what the stats now reach and queues the news, so Settings and the island never disagree
        void MilestoneUnlock()
        {
            var fresh = Milestones.Evaluate(MilestoneNow(), milestoneDates, DateTime.Now.ToString("yyyy-MM-dd"), false);
            if (fresh.Count == 0) return;
            SaveMilestones();
            if (milestonePending.Count == 0) milestonePendingUtc = DateTime.UtcNow;
            milestonePending.AddRange(fresh);
        }

        // Once a second: unlock what the stats now reach, then say so once the island is free
        void MilestoneTick()
        {
            if (IsDisposed || Disposing) return;
            LoadMilestones();
            MilestoneUnlock();
            if (milestonePending.Count == 0) return;
            // Quiet states and a busy island hold the toast; an old one is left to Settings
            if ((DateTime.UtcNow - milestonePendingUtc).TotalSeconds > 90) { milestonePending.Clear(); return; }
            if (toast != null || expanded) return;
            var t = ShowToast(View.Info, 3.4, 2, false, true);
            if (t == null) return;
            bool one = milestonePending.Count == 1;
            t.Glyph = '\uE734';
            t.Title = one ? Lang.F("Pencapaian terbuka: {0}", Milestones.TitleOf(milestonePending[0])) : Lang.F("{0} pencapaian terbuka", milestonePending.Count);
            t.Detail = one ? "" : Lang.T("Lihat di Pengaturan");
            t.LevelUpUtc = DateTime.UtcNow;
            milestonePending.Clear();
        }
    }
}
