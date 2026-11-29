using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace GlobalReminder
{
    public sealed class Reminder
    {
        public string Id { get; set; }
        public string Text { get; set; }
        public DateTime DueUtc { get; set; }
        public DateTime AttemptUtc { get; set; }
        public string Status { get; set; }
        public string Detail { get; set; }
        public string RequestId { get; set; }
    }

    public sealed class ReminderData
    {
        public string ProtectedToken { get; set; }
        public bool StartupInitialized { get; set; }
        public string RecoveryDirectory { get; set; }
        public List<Reminder> Items { get; set; }
        public ReminderData() { Items = new List<Reminder>(); }
    }

    internal sealed class Store
    {
        internal static readonly string UserKey = WindowsIdentity.GetCurrent().User.Value;
        internal static readonly string DefaultPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GlobalReminder", "reminders.json");
        private readonly string path;
        private readonly string mutexName;
        internal string BackupError { get; private set; }

        internal Store(string path)
        {
            this.path = path;
            using (var sha = SHA256.Create())
            {
                var hash = Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
                mutexName = @"Local\GlobalReminder.Data." + UserKey + "." + hash.Replace('/', '_');
            }
        }

        internal T Access<T>(Func<ReminderData, T> action, bool write)
        {
            using (var mutex = new Mutex(false, mutexName))
            {
                try
                {
                    try { if (!mutex.WaitOne(5000)) throw new IOException("提醒清单正在使用，请稍后再试。"); }
                    catch (AbandonedMutexException) { }
                    var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    var data = File.Exists(path)
                        ? json.Deserialize<ReminderData>(File.ReadAllText(path, Encoding.UTF8))
                        : new ReminderData();
                    if (data == null || data.Items == null) throw new IOException("无法读取提醒清单。");
                    var result = action(data);
                    if (write)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                        try
                        {
                            File.WriteAllText(temp, json.Serialize(data), new UTF8Encoding(false));
                            if (File.Exists(path)) File.Replace(temp, path, null);
                            else File.Move(temp, path);
                            if (!String.IsNullOrWhiteSpace(data.RecoveryDirectory))
                            {
                                try { PortableBackup.Export(data, data.RecoveryDirectory); BackupError = null; }
                                catch (Exception) { BackupError = "恢复副本更新失败，请检查 OneDrive 文件夹是否可用。提醒仍保存在本机。"; }
                            }
                        }
                        finally { if (File.Exists(temp)) File.Delete(temp); }
                    }
                    return result;
                }
                finally
                {
                    try { mutex.ReleaseMutex(); } catch (ApplicationException) { }
                }
            }
        }

        internal bool Ready()
        {
            return Access(data => !String.IsNullOrEmpty(ReadToken(data)), false);
        }

        internal static string ReadToken(ReminderData data)
        {
            if (String.IsNullOrEmpty(data.ProtectedToken)) return null;
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(
                    Convert.FromBase64String(data.ProtectedToken), null, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException) { return null; }
            catch (FormatException) { return null; }
        }

        internal void SaveToken(string token)
        {
            Access(data =>
            {
                data.ProtectedToken = String.IsNullOrWhiteSpace(token) ? null : Convert.ToBase64String(
                    ProtectedData.Protect(Encoding.UTF8.GetBytes(token.Trim()), null, DataProtectionScope.CurrentUser));
                return true;
            }, true);
        }

        internal Reminder Set(string id, string text, DateTime dueUtc)
        {
            text = text.Trim();
            if (text.Length == 0 || text.Length > 500) throw new ArgumentException("提醒内容应为 1 至 500 个字符。");
            if (dueUtc <= DateTime.UtcNow) throw new ArgumentException("请选择未来的时间。");
            return Access(data =>
            {
                var item = id == null ? new Reminder { Id = Guid.NewGuid().ToString("N") } : Pending(data, id);
                item.Text = text;
                item.DueUtc = dueUtc;
                item.Status = "待发送";
                item.Detail = null;
                if (id == null) data.Items.Add(item);
                return item;
            }, true);
        }

        internal Reminder CreateOnce(string requestId, string text, DateTime dueUtc)
        {
            if (String.IsNullOrWhiteSpace(requestId) || requestId.Length > 128)
                throw new ArgumentException("请提供 1 至 128 个字符的请求编号。");
            if (String.IsNullOrWhiteSpace(text) || text.Trim().Length > 500)
                throw new ArgumentException("提醒内容应为 1 至 500 个字符。");
            text = text.Trim();
            return Access(data =>
            {
                var existing = data.Items.SingleOrDefault(row => row.RequestId == requestId);
                if (existing != null)
                {
                    if (existing.Text != text || existing.DueUtc != dueUtc)
                        throw new InvalidOperationException("此请求编号已有不同内容，请查询原提醒或使用新的编号。");
                    return existing;
                }
                if (dueUtc <= DateTime.UtcNow) throw new ArgumentException("请选择未来的时间。");
                var item = new Reminder { Id = Guid.NewGuid().ToString("N"), RequestId = requestId,
                    Text = text, DueUtc = dueUtc, Status = "待发送" };
                data.Items.Add(item);
                return item;
            }, true);
        }

        internal void Cancel(string id)
        {
            Access(data => { Pending(data, id).Status = "已取消"; return true; }, true);
        }

        private static Reminder Pending(ReminderData data, string id)
        {
            var item = data.Items.SingleOrDefault(row => row.Id == id);
            if (item == null || (item.Status != "待发送" && item.Status != "恢复待确认")) throw new InvalidOperationException("这条提醒已离开待发送清单，请刷新后再试。");
            return item;
        }

        internal void Recover()
        {
            Access(data =>
            {
                foreach (var item in data.Items.Where(row => row.Status == "发送中"))
                {
                    item.Status = "结果待确认";
                    item.Detail = "上一次发送中断。请在 PushPlus 查看记录。";
                }
                return true;
            }, true);
        }

        internal void Dispatch(DateTime utcNow, Func<string, string, string, Delivery> send)
        {
            string token = null;
            var item = Access(data =>
            {
                token = ReadToken(data);
                if (String.IsNullOrEmpty(token)) return null;
                var due = data.Items.Where(row => row.Status == "待发送" && row.DueUtc <= utcNow)
                    .OrderBy(row => row.DueUtc).FirstOrDefault();
                if (due != null)
                {
                    due.Status = "发送中";
                    due.AttemptUtc = utcNow;
                }
                return due;
            }, true);
            if (item == null) return;
            Delivery result;
            try { result = send(token, "全局提醒", item.Text); }
            catch (Exception)
            {
                result = new Delivery("结果待确认", "发送过程中断。请在 PushPlus 查看记录。");
            }
            Access(data =>
            {
                var saved = data.Items.Single(row => row.Id == item.Id);
                saved.Status = result.Status;
                saved.Detail = result.Detail;
                return true;
            }, true);
        }

    }

    internal sealed class Delivery
    {
        internal readonly string Status;
        internal readonly string Detail;
        internal Delivery(string status, string detail) { Status = status; Detail = detail; }
    }

    internal static class PushPlus
    {
        internal static Delivery Interpret(string response)
        {
            try
            {
                var payload = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(response);
                object raw;
                int code;
                if (payload != null && payload.TryGetValue("code", out raw) &&
                    Int32.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), out code))
                    return code == 200
                        ? new Delivery("已提交", "PushPlus 已受理。手机送达可在 App 中确认。")
                        : new Delivery("发送失败", "PushPlus 返回错误码 " + code.ToString(CultureInfo.InvariantCulture) + "。");
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return new Delivery("结果待确认", "PushPlus 返回了无法识别的响应。");
        }

        internal static Delivery Send(string token, string title, string text)
        {
            try
            {
                var request = (HttpWebRequest)WebRequest.Create("https://www.pushplus.plus/send");
                request.Method = "POST";
                request.ContentType = "application/json; charset=utf-8";
                request.AllowAutoRedirect = false;
                request.Timeout = 15000;
                request.ReadWriteTimeout = 15000;
                byte[] body = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(
                    new { token = token, title = title, content = text, channel = "app", template = "txt" }));
                request.ContentLength = body.Length;
                using (var stream = request.GetRequestStream()) stream.Write(body, 0, body.Length);
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    return Interpret(reader.ReadToEnd());
            }
            catch (WebException ex)
            {
                if (ex.Response != null)
                {
                    using (var response = (HttpWebResponse)ex.Response)
                        return new Delivery("结果待确认", "请求返回 HTTP " + (int)response.StatusCode + "。");
                }
                return new Delivery("结果待确认", "连接中断或超时。请在 PushPlus 核对后再补发。");
            }
        }
    }
}
