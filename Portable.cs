using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace GlobalReminder
{
    // Recovery copies are deliberately separate from the live store. They contain
    // reminders only: never a PushPlus credential or a machine's startup setting.
    internal sealed class PortableSnapshot
    {
        public int FormatVersion { get; set; }
        public DateTime SavedUtc { get; set; }
        public List<Reminder> Items { get; set; }
    }

    internal static class PortableBackup
    {
        private const long MaximumBytes = 10 * 1024 * 1024;
        private static readonly string[] Statuses = {
            "待发送", "发送中", "已提交", "发送失败", "结果待确认", "已取消", "恢复待确认"
        };

        internal static string BackupPath(string directory)
        {
            return Path.Combine(NormalizeDirectory(directory), "恢复数据", "reminders.json");
        }

        internal static string PreviousPath(string directory)
        {
            return Path.Combine(NormalizeDirectory(directory), "恢复数据", "reminders.previous.json");
        }

        internal static void ConfigureRecoveryBackup(Store store, string directory)
        {
            string target = NormalizeDirectory(directory);
            // A drive-relative path such as C:folder has a root of length two.
            string root = Path.GetPathRoot(directory);
            if (String.IsNullOrEmpty(root) || root.Length < 3)
                throw new ArgumentException("请填写有效的完整文件夹路径。");
            store.Access(data =>
            {
                bool sameDirectory = !String.IsNullOrWhiteSpace(data.RecoveryDirectory) &&
                    String.Equals(BackupPath(data.RecoveryDirectory), BackupPath(target), StringComparison.OrdinalIgnoreCase);
                if (!sameDirectory && (File.Exists(BackupPath(target)) || File.Exists(PreviousPath(target))))
                    throw new InvalidOperationException("此文件夹已有恢复副本。请另选文件夹，或使用「从副本恢复」。");
                Export(data, target);
                data.RecoveryDirectory = target;
                return true;
            }, true);
        }

        internal static void Export(ReminderData data, string directory)
        {
            if (data == null || data.Items == null)
                throw new InvalidDataException("本机提醒清单不完整，未更新恢复副本。");
            var snapshot = new PortableSnapshot {
                FormatVersion = 1, SavedUtc = DateTime.UtcNow,
                Items = data.Items.Select(Clone).ToList()
            };
            Validate(snapshot);
            var json = Serializer();
            string destination = BackupPath(directory);
            if (File.Exists(destination))
            {
                // Do not silently destroy an unreadable backup or create churn on
                // each scheduler tick. SavedUtc changes only when reminders change.
                var prior = Read(directory);
                if (String.Equals(json.Serialize(prior.Items), json.Serialize(snapshot.Items), StringComparison.Ordinal))
                    return;
            }
            string payload = json.Serialize(snapshot);
            if (Encoding.UTF8.GetByteCount(payload) > MaximumBytes)
                throw new InvalidDataException("恢复副本超过 10 MB，未写入。");
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temporary, payload, new UTF8Encoding(false));
                if (File.Exists(destination)) File.Replace(temporary, destination, PreviousPath(directory));
                else File.Move(temporary, destination);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        internal static PortableSnapshot Read(string directory)
        {
            string file = BackupPath(directory);
            string payload;
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.Length <= 0 || stream.Length > MaximumBytes)
                    throw new InvalidDataException("恢复副本大小异常，未读取。");
                using (var reader = new StreamReader(stream, new UTF8Encoding(false, true), true))
                    payload = reader.ReadToEnd();
            }
            PortableSnapshot snapshot;
            try { snapshot = Serializer().Deserialize<PortableSnapshot>(payload); }
            catch (ArgumentException error) { throw new InvalidDataException("恢复副本格式损坏，未导入。", error); }
            catch (InvalidOperationException error) { throw new InvalidDataException("恢复副本格式损坏，未导入。", error); }
            Validate(snapshot);
            return snapshot;
        }

        internal static int Restore(Store store, string directory)
        {
            if (store == null) throw new ArgumentNullException("store");
            var snapshot = Read(directory);
            string recoveryDirectory = NormalizeDirectory(directory);
            return store.Access(data =>
            {
                if (data.Items.Count != 0)
                    throw new InvalidOperationException("本机已有提醒记录，不能用恢复副本覆盖或合并。");
                var recovered = snapshot.Items.Select(Clone).ToList();
                foreach (var item in recovered.Where(x => x.Status == "待发送" || x.Status == "发送中"))
                {
                    string previousStatus = item.Status;
                    item.Status = "恢复待确认";
                    item.Detail = "从恢复副本取回，原状态：" + previousStatus +
                        "。先停用旧电脑的提醒程序，核对 PushPlus 记录；编辑并保存新的发送时间后才会恢复发送。" +
                        (String.IsNullOrEmpty(item.Detail) ? "" : " 原记录：" + item.Detail);
                }
                data.Items = recovered;
                data.RecoveryDirectory = recoveryDirectory;
                // Keep this installation's credential/startup state. Neither is
                // contained in the recovery envelope, so neither is imported.
                return recovered.Count;
            }, true);
        }

        internal static string CopyExecutable(string source, string destinationDirectory)
        {
            source = Path.GetFullPath(source);
            string directory = NormalizeDirectory(destinationDirectory);
            string destination = Path.Combine(directory, "GlobalReminder.exe");
            if (!File.Exists(source)) throw new FileNotFoundException("找不到当前程序。", source);
            if (String.Equals(source, destination, StringComparison.OrdinalIgnoreCase)) return destination;
            if (File.Exists(destination))
            {
                if (EqualFiles(source, destination)) return destination;
                throw new IOException("目标目录已有不同版本的 GlobalReminder.exe；请选一个新的空目录，原程序已保留。");
            }
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, ".GlobalReminder-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.Copy(source, temporary, false);
                if (!EqualFiles(source, temporary)) throw new IOException("复制后核对失败，未启用新程序。");
                File.Move(temporary, destination);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
            return destination;
        }

        private static bool EqualFiles(string first, string second)
        {
            if (new FileInfo(first).Length != new FileInfo(second).Length) return false;
            using (var sha = SHA256.Create())
            using (var one = File.OpenRead(first))
            using (var two = File.OpenRead(second))
                return sha.ComputeHash(one).SequenceEqual(sha.ComputeHash(two));
        }

        private static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = (int)MaximumBytes, RecursionLimit = 32 };
        }

        private static string NormalizeDirectory(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory)) throw new ArgumentException("请选择保存恢复副本的文件夹。");
            return Path.GetFullPath(directory);
        }

        private static Reminder Clone(Reminder item)
        {
            if (item == null) throw new InvalidDataException("恢复副本包含空记录。");
            return new Reminder { Id = item.Id, RequestId = item.RequestId, Text = item.Text, DueUtc = item.DueUtc,
                AttemptUtc = item.AttemptUtc, Status = item.Status, Detail = item.Detail };
        }

        private static void Validate(PortableSnapshot snapshot)
        {
            if (snapshot == null || snapshot.FormatVersion != 1 || snapshot.Items == null ||
                snapshot.SavedUtc.Year < 2000 || snapshot.SavedUtc.Year > 2100)
                throw new InvalidDataException("恢复副本版本或日期不受支持，未导入。");
            var identifiers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in snapshot.Items)
            {
                if (item == null || String.IsNullOrWhiteSpace(item.Id) || item.Id.Length > 128 ||
                    item.Id.Any(Char.IsControl) || !identifiers.Add(item.Id) ||
                    String.IsNullOrWhiteSpace(item.Text) || item.Text.Length > 500 ||
                    item.DueUtc.Year < 2000 || item.DueUtc.Year > 2100 ||
                    (item.AttemptUtc != DateTime.MinValue && (item.AttemptUtc.Year < 2000 || item.AttemptUtc.Year > 2100)) ||
                    !Statuses.Contains(item.Status) || (item.Detail != null && item.Detail.Length > 10000) ||
                    (item.RequestId != null && (item.RequestId.Length > 200 || item.RequestId.Any(Char.IsControl))))
                    throw new InvalidDataException("恢复副本存在重复编号或无效记录，未导入。");
            }
        }
    }
}
