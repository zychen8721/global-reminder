using System;
using System.IO;
using System.Linq;
using System.Text;
using GlobalReminder;

internal static class PortableVerification
{
    private static int passed;
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        passed++;
        Console.WriteLine("PASS " + label);
    }
    private static void Throws(Action action, string label)
    {
        bool failed = false;
        try { action(); } catch (IOException) { failed = true; } catch (InvalidDataException) { failed = true; } catch (InvalidOperationException) { failed = true; }
        Check(failed, label);
    }
    private static Reminder Item(string id, string status)
    {
        return new Reminder { Id = id, RequestId = "request-" + id, Text = "模拟提醒 " + id,
            DueUtc = DateTime.UtcNow.AddHours(2), Status = status, Detail = "原有说明" };
    }
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        string root = args.Length == 0
            ? Path.Combine(Directory.GetCurrentDirectory(), "qa", "portable-" + Guid.NewGuid().ToString("N"))
            : Path.GetFullPath(args[0]);
        Directory.CreateDirectory(root);
        try
        {
            string backup = Path.Combine(root, "OneDrive-simulated");
            var original = new ReminderData { ProtectedToken = "DO-NOT-EXPORT-THIS", StartupInitialized = true };
            original.Items.Add(Item("pending", "待发送"));
            original.Items.Add(Item("inflight", "发送中"));
            original.Items.Add(Item("submitted", "已提交"));
            PortableBackup.Export(original, backup);
            string payload = File.ReadAllText(PortableBackup.BackupPath(backup), Encoding.UTF8);
            Check(!payload.Contains("ProtectedToken") && !payload.Contains("DO-NOT-EXPORT-THIS") && !payload.Contains("StartupInitialized") && !payload.Contains("RecoveryDirectory"), "backup contains no credential or machine settings");
            var copied = PortableBackup.Read(backup);
            Check(copied.FormatVersion == 1 && copied.Items.Count == 3 && copied.Items.Select(x => x.Id).SequenceEqual(original.Items.Select(x => x.Id)), "backup preserves record identifiers");
            Check(copied.Items[0].DueUtc.ToUniversalTime() == original.Items[0].DueUtc.ToUniversalTime().AddTicks(-(original.Items[0].DueUtc.Ticks % TimeSpan.TicksPerMillisecond)), "backup preserves due date at JSON millisecond precision");
            DateTime timestamp = File.GetLastWriteTimeUtc(PortableBackup.BackupPath(backup));
            PortableBackup.Export(original, backup);
            Check(timestamp == File.GetLastWriteTimeUtc(PortableBackup.BackupPath(backup)), "unchanged reminder list does not rewrite backup");
            original.Items[0].Text = "修改后的模拟提醒";
            PortableBackup.Export(original, backup);
            Check(File.Exists(PortableBackup.PreviousPath(backup)) && File.ReadAllText(PortableBackup.PreviousPath(backup), Encoding.UTF8) == payload, "atomic replacement retains previous recovery copy");
            original.Items[0].Text = "再次修改后的模拟提醒";
            PortableBackup.Export(original, backup);
            Check(File.Exists(PortableBackup.PreviousPath(backup)) && Directory.GetFiles(Path.GetDirectoryName(PortableBackup.BackupPath(backup))).Length == 2, "repeated export retains one bounded previous copy");

            var store = new Store(Path.Combine(root, "restored", "reminders.json"));
            int imported = PortableBackup.Restore(store, backup);
            var restored = store.Access(data => data, false);
            Check(imported == 3 && restored.Items.Select(x => x.Id).SequenceEqual(original.Items.Select(x => x.Id)), "restore keeps all identifiers");
            Check(restored.Items.Select(x => x.RequestId).SequenceEqual(original.Items.Select(x => x.RequestId)), "restore retains idempotency request identifiers");
            Check(restored.Items[0].Status == "恢复待确认" && restored.Items[1].Status == "恢复待确认" && restored.Items[2].Status == "已提交", "restored pending and in-flight records cannot dispatch");
            Check(restored.ProtectedToken == null && !restored.StartupInitialized && restored.RecoveryDirectory == Path.GetFullPath(backup), "restore imports no credential or startup status");
            string localBefore = File.ReadAllText(Path.Combine(root, "restored", "reminders.json"));
            Throws(() => PortableBackup.Restore(store, backup), "nonempty local store is not overwritten");
            Check(localBefore == File.ReadAllText(Path.Combine(root, "restored", "reminders.json")), "refused restore leaves local store unchanged");

            string backupBefore = File.ReadAllText(PortableBackup.BackupPath(backup));
            original.Items.Add(Item("pending", "待发送"));
            Throws(() => PortableBackup.Export(original, backup), "duplicate identifier is rejected before export");
            Check(backupBefore == File.ReadAllText(PortableBackup.BackupPath(backup)), "invalid export does not change valid recovery data");
            original.Items.RemoveAt(original.Items.Count - 1);
            string corrupted = Path.Combine(root, "corrupt");
            Directory.CreateDirectory(Path.GetDirectoryName(PortableBackup.BackupPath(corrupted)));
            File.WriteAllText(PortableBackup.BackupPath(corrupted), "{broken", Encoding.UTF8);
            Throws(() => PortableBackup.Read(corrupted), "corrupt JSON is rejected");
            Throws(() => PortableBackup.Export(original, corrupted), "corrupt existing backup is not silently replaced");
            string duplicate = backupBefore.Replace("\"Id\":\"inflight\"", "\"Id\":\"pending\"");
            File.WriteAllText(PortableBackup.BackupPath(corrupted), duplicate, Encoding.UTF8);
            Throws(() => PortableBackup.Read(corrupted), "duplicate identifier from disk is rejected");

            string source = Path.Combine(root, "source.exe");
            File.WriteAllBytes(source, new byte[] { 77, 90, 1, 2, 3, 4 });
            string application = Path.Combine(root, "app");
            string installed = PortableBackup.CopyExecutable(source, application);
            Check(File.Exists(source) && File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(installed)), "executable copy preserves source and exact bytes");
            Check(installed == PortableBackup.CopyExecutable(source, application), "same executable copy is idempotent");
            File.WriteAllBytes(source, new byte[] { 77, 90, 5, 6 });
            Throws(() => PortableBackup.CopyExecutable(source, application), "different existing executable is not overwritten");
            Check(File.ReadAllBytes(installed).SequenceEqual(new byte[] { 77, 90, 1, 2, 3, 4 }), "refused executable replacement preserves target");

            string backupOnlyDirectory = Path.Combine(root, "backup-only");
            string backupOnlyStorePath = Path.Combine(root, "backup-store", "reminders.json");
            var backupOnlyStore = new Store(backupOnlyStorePath);
            const string localToken = "backup-only-verification-token";
            backupOnlyStore.SaveToken(localToken);
            var firstReminder = backupOnlyStore.Set(null, "用于备份的模拟提醒", DateTime.UtcNow.AddHours(4));
            PortableBackup.ConfigureRecoveryBackup(backupOnlyStore, backupOnlyDirectory);
            var reopenedStore = new Store(backupOnlyStorePath);
            Check(reopenedStore.Access(data => data.RecoveryDirectory, false) == Path.GetFullPath(backupOnlyDirectory) &&
                PortableBackup.Read(backupOnlyDirectory).Items.Single().Id == firstReminder.Id,
                "backup-only creates the first copy and persists the chosen directory");
            string backupOnlyFile = PortableBackup.BackupPath(backupOnlyDirectory);
            string initialCopy = File.ReadAllText(backupOnlyFile);
            Check(reopenedStore.Access(Store.ReadToken, false) == localToken &&
                !initialCopy.Contains(localToken) && !initialCopy.Contains("ProtectedToken") &&
                !Directory.EnumerateFiles(backupOnlyDirectory, "*.exe", SearchOption.AllDirectories).Any(),
                "backup-only keeps the token local and copies no executable");

            PortableBackup.ConfigureRecoveryBackup(reopenedStore, Path.Combine(backupOnlyDirectory, "."));
            Check(File.ReadAllText(backupOnlyFile) == initialCopy, "reselecting the same normalized directory preserves its backup");
            reopenedStore.Set(null, "后续新增的模拟提醒", DateTime.UtcNow.AddHours(5));
            Check(PortableBackup.Read(backupOnlyDirectory).Items.Count == 2,
                "later reminder changes update the selected backup automatically");
            Throws(() => PortableBackup.ConfigureRecoveryBackup(reopenedStore, backup),
                "backup-only refuses a directory with an unrelated recovery copy");
            Check(reopenedStore.Access(data => data.RecoveryDirectory, false) == Path.GetFullPath(backupOnlyDirectory) &&
                File.ReadAllText(PortableBackup.BackupPath(backup)) == backupBefore,
                "a directory collision preserves the previous setting and existing backup");
            string newDestination = Path.Combine(root, "backup-next");
            PortableBackup.ConfigureRecoveryBackup(reopenedStore, newDestination);
            reopenedStore.Set(null, "第三条模拟提醒", DateTime.UtcNow.AddHours(6));
            Check(PortableBackup.Read(newDestination).Items.Count == 3 &&
                PortableBackup.Read(backupOnlyDirectory).Items.Count == 2,
                "switching backup directories sends later updates only to the new destination");
            Console.WriteLine("PASSED " + passed + "; isolated data: " + root);
            return 0;
        }
        catch (Exception error)
        {
            Console.WriteLine(error);
            Console.WriteLine("Failed fixtures retained at " + root);
            return 1;
        }
    }
}
