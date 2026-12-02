// Passive regression check. Compile with: build.cmd <temporary-output.exe> tests\checks\unreadable_data_check.cs
// Load the resulting assembly in a fresh STA process and call Deskmate.UnreadableDataCheck.Run().
// Set DESKMATE_DIR to an isolated directory beneath TEMP\Sentinel before loading the assembly.
// Covers: a data file that is locked when it is read must never be written back over.
using System;
using System.IO;
using System.Text;

namespace Deskmate
{
    public static class UnreadableDataCheck
    {
        static int assertions;
        static void Check(bool value, string label)
        {
            if (!value) throw new Exception(label);
            assertions++;
        }

        public static string Run()
        {
            string root = Path.GetFullPath(Settings.Dir);
            string temporary = Path.Combine(Path.GetTempPath(), "Sentinel") + Path.DirectorySeparatorChar;
            if (!root.StartsWith(temporary, StringComparison.OrdinalIgnoreCase)) throw new Exception("Isolated data required");
            Directory.CreateDirectory(root);

            // A placeholder marker is only ever set on values that came from a failed read
            Check(!UnreadableData.Is(new System.Collections.Generic.List<TodoItem>()), "Fresh lists are not placeholders");
            Check(UnreadableData.Is(UnreadableData.Mark(new System.Collections.Generic.List<TodoItem>())), "Marked list is a placeholder");

            // Tasks: write one task, then lock the file the way sync or antivirus might
            string tasksPath = Path.Combine(root, "tugas.tsv");
            string original = "task1\t0\t\t0\t\t\tBeli susu\t\t\t\t\t\t\t\t\n";
            File.WriteAllBytes(tasksPath, new UTF8Encoding(false).GetBytes(original));
            using (var locked = new FileStream(tasksPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var placeholder = TodoFile.Load();
                Check(UnreadableData.Is(placeholder), "Locked tasks file yields a placeholder");
                Check(!TodoFile.Save(placeholder), "Placeholder tasks are never saved");
            }
            Check(File.ReadAllText(tasksPath) == original, "Tasks file is untouched after a refused save");

            var readable = TodoFile.Load();
            Check(!UnreadableData.Is(readable) && readable.Count == 1, "Readable tasks file loads normally");
            Check(TodoFile.Save(readable), "Readable tasks save normally");

            // Note meta: the same rule applies to the map and to the deleted-on-Drive list
            string metaPath = Path.Combine(root, "catatan-meta.tsv");
            string metaOriginal = "catatan1.md\t#fff\tkerja\t0\tdrive-1\t2026-12-01T00:00:00.0000000Z\n";
            File.WriteAllBytes(metaPath, new UTF8Encoding(false).GetBytes(metaOriginal));
            using (var locked = new FileStream(metaPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var map = NoteFiles.LoadMeta();
                Check(UnreadableData.Is(map), "Locked meta file yields a placeholder map");
                Check(!NoteFiles.SaveMeta(map), "Placeholder meta map is never saved");
            }
            Check(File.ReadAllText(metaPath) == metaOriginal, "Meta file is untouched after a refused save");
            Check(NoteFiles.SaveMeta(NoteFiles.LoadMeta()), "Readable meta saves normally");

            string deletedPath = Path.Combine(root, "catatan-deleted.txt");
            string deletedOriginal = "drive-9";
            File.WriteAllBytes(deletedPath, new UTF8Encoding(false).GetBytes(deletedOriginal));
            using (var locked = new FileStream(deletedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var ids = NoteFiles.LoadDeletedDrive();
                Check(UnreadableData.Is(ids), "Locked deleted-list yields a placeholder");
                NoteFiles.SaveDeletedDrive(ids);
            }
            Check(File.ReadAllText(deletedPath) == deletedOriginal, "Deleted-on-Drive list is untouched after a refused save");

            return "Unreadable data guard: " + assertions + " assertions passed";
        }
    }
}
