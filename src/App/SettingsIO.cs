using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace Deskmate
{
    // Export, import, reset; secrets never travel
    partial class Island
    {
        // Preferences only; tokens, ports, pairing and state stay out
        static readonly HashSet<string> Portable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "material", "theme", "lyrics", "lyrics.online", "visualizer", "music.view", "notif", "notif.content", "notif.apps", "notif.vip",
            "agent.wait", "agent.quota", "update.check", "update.auto", "accent", "monitor", AllIslandScreensKey, "focus.break", "focus.hold", "dock", "position", "panel.width", "panel.tabs",
            "google.tasks", "google.drive.notes", "tasks.sort",
            "place", "reserve.top", "place.inset", "place.y", "place.drag", "home.cards", "home.sort", "tabs.trigger",
            "dockbar.on", "dockbar.replace", "dockbar.reserve", "dockbar.magnify", "dockbar.pins", "dockbar.pins.follow", "dockbar.work", "dockbar.suruh",
            "dockbar.w.clock", "dockbar.w.media", "dockbar.w.ai", "dockbar.w.timer", "dockbar.w.weather", "dockbar.w.battery", "dockbar.w.system", "dockbar.style", "dockbar.size", "dockbar.height", "dockbar.mag", "dockbar.hide", "dockbar.revealdelay", "dockbar.previews", DockWindowMotion.Setting, "dockbar.badges", "dockbar.taskview", "dockbar.capture",
            "panel.first", "panel.open", "panel.delay", "mini", "mini.notif", "island.eyes", "island.follow", "idle.face", "island.except",
            "prompter.wpm", "prompter.size", "prompter.mirror", "prompter.width", "prompter.height", "prompter.bg", "lang", "capture.show",
            "a11y.announce", "clipboard", "downloads", "class.island", "shelf", "shelf.keep", "shelf.expire", "convert", "shots", "drives", "guard",
            "meeting", "keys.caps", "keys.num", "keys.lang", "keys.combo", "keys.combo.sound", "keys.combo.sound.profile", "keys.combo.fever", "keys.combo.penalty", "keys.combo.enter", "keys.combo.rpg", "keys.combo.quest.chars", "keys.combo.quest.combos", "battery.unplug", "note.to", "dnd", "dnd.follow", "motion.reduce", "motion.feel", "motion.juice",
            "pray", "pray.city", "pray.before", "drink", "drink.every", "drink.goal", "eyes", "stretch", "stretch.every", "theme.pack",
            "theme.voice", "weather", "clock.24", "style.preset", "look.pattern", "look.custom", "look.bg", "look.text", "look.accent", "wall.sync", "sound.agent", "phone.notifs", "phone.otp",
            "sound.drink", "sound.eyes", "sound.stretch", "sound.pray", "sound.pray.before", "ibadah.count",
            "notif.banner", NotifAppRulesKey, "share.mode", "idle.left", "idle.right", "tidy", "tidy.layout", "tidy.nudge", "ai.text", "ai.stt", "calendar.holidays",
            "ingat", "ingat.text", "ingat.ocr", "ingat.clip", "ingat.rapat", "ingat.pet", "ingat.ai", "ingat.embed", "ingat.embed.min", "ingat.block.apps", "ingat.block.sites", "ingat.keep.events", "ingat.keep.days", "ingat.chat", "ingat.typed", "ingat.assist",
        };

        // Kept on reset: identity, links, internal state
        static readonly string[] KeepOnReset = { "agent.token", "agent.port", "phone", "phone.port", "kulia.url", "kulia.key", "settings.v", "tabs.convert", "whatsnew.seen", "tour.done", "setup.done" };

        static bool IsPortable(string key) { return Portable.Contains(key) || key.StartsWith("key.", StringComparison.OrdinalIgnoreCase) || key.StartsWith("ibadah.", StringComparison.OrdinalIgnoreCase); }

        public int ExportSettings(string path)
        {
            var keys = settings.Keys();
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            var sb = new StringBuilder("# Deskmate " + AppVersion + "\r\n");
            int n = 0;
            foreach (var k in keys)
            {
                if (!IsPortable(k)) continue;
                sb.Append(k).Append('=').Append(settings.Get(k, "")).Append("\r\n");
                n++;
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            return n;
        }

        // Known keys only, values trimmed and capped
        public int ImportSettings(string path)
        {
            var info = new FileInfo(path);
            if (info.Length > 64 * 1024) throw new InvalidDataException("too large");
            int n = 0;
            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = raw.Trim().TrimStart('\uFEFF');
                int eq = line.IndexOf('=');
                if (line.Length == 0 || line[0] == '#' || eq <= 0) continue;
                string key = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
                if (!IsPortable(key) || value.Length > 2000) continue;
                var clean = new StringBuilder();
                foreach (char c in value) if (!char.IsControl(c)) clean.Append(c);
                settings.Set(key, clean.ToString());
                n++;
            }
            if (n > 0)
            {
                settings.Save();
                if (hub != null) hub.WaitSeconds = AgentHub.ClampWait(settings.GetInt("agent.wait", AgentHub.DefaultWaitSeconds));
            }
            return n;
        }

        public void ResetSettings()
        {
            foreach (var k in settings.Keys())
                if (Array.IndexOf(KeepOnReset, k) < 0) settings.Remove(k);
            settings.Save();
            if (hub != null) hub.WaitSeconds = AgentHub.ClampWait(settings.GetInt("agent.wait", AgentHub.DefaultWaitSeconds));
        }

        // New process waits for this one, like an update
        public void RestartDeskmate()
        {
            try { Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--after " + Process.GetCurrentProcess().Id) { UseShellExecute = false }); }
            catch (Exception ex) { Log.Write("restart: " + ex.Message); return; }
            Close();
        }
    }
}
