using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace GlobalReminder
{
    internal static class Program
    {
        internal const string Title = "全局提醒";
        internal static readonly string TrayMutex = @"Local\GlobalReminder.Tray." + Store.UserKey;
        internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string RunName = "GlobalReminder";
        internal static string StartupCommand
        {
            get { return "\"" + Application.ExecutablePath + "\" --tray"; }
        }

        internal static bool StartupEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && String.Equals(key.GetValue(RunName) as string, StartupCommand, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool? StartupStatus()
        {
            try { return StartupEnabled(); }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal static void InitializeStartup(Store store)
        {
            if (store.Access(data => data.StartupInitialized, false))
            {
                // Refresh an enabled entry after an executable is moved or upgraded.
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    if (key == null || String.IsNullOrWhiteSpace(key.GetValue(RunName) as string)) return;
                }
                if (!StartupEnabled()) SetStartup(true);
                return;
            }
            SetStartup(true);
            store.Access(data => { data.StartupInitialized = true; return true; }, true);
        }

        internal static void SetStartup(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (enabled) key.SetValue(RunName, StartupCommand);
                else key.DeleteValue(RunName, false);
            }
        }

        internal static void SetStartupExecutable(string executable)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                key.SetValue(RunName, "\"" + executable + "\" --tray");
        }

        [STAThread]
        private static int Main(string[] args)
        {
            System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);
            var store = new Store(Store.DefaultPath);
            if (args.Length == 1 && args[0] == "--mcp")
            {
                using (var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false, true)))
                using (var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true })
                    return Mcp.Run(store, input, output, IsRunning);
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool tray = args.Length == 1 && args[0] == "--tray";
            bool moved = args.Length == 1 && args[0] == "--after-move";
            if (args.Length > 0 && !tray && !moved)
            {
                try { return Command(args, store); }
                catch (Exception ex)
                {
                    Write(new { ok = false, error = ex is ArgumentException || ex is InvalidOperationException
                        ? ex.Message : "无法完成操作，请检查 Windows 权限和提醒数据。" });
                    return 1;
                }
            }
            using (var mutex = new Mutex(false, TrayMutex))
            {
                bool acquired;
                try { acquired = mutex.WaitOne(moved ? 15000 : 0); } catch (AbandonedMutexException) { acquired = true; }
                if (!acquired)
                {
                    if (!tray) MessageBox.Show("程序已经在后台运行，请从系统托盘打开。", Title);
                    return 0;
                }
                try
                {
                    var app = new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                    using (var window = new ReminderWindow(store, tray))
                    {
                        app.SessionEnding += (s, e) => window.EndSession();
                        app.Startup += async (s, e) =>
                        {
                            if (!tray) window.Show();
                            await window.StartAsync(!tray);
                        };
                        app.Run();
                    }
                    return 0;
                }
                catch (Exception)
                {
                    MessageBox.Show("无法启动。请检查本机提醒数据和文件权限。", Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        private static int Command(string[] args, Store store)
        {
            switch (args[0])
            {
                case "--enable-startup":
                    if (args.Length != 1) break;
                    SetStartup(true);
                    if (!StartupEnabled()) throw new InvalidOperationException("登录启动项写入后核对失败。");
                    Write(new { ok = true, startup = true });
                    return 0;
                case "--status":
                    if (args.Length != 1) break;
                    Write(new { ok = true, channel = "PushPlus App", configured = store.Ready(),
                        running = RunningStatus(), startup = StartupStatus() });
                    return 0;
                case "--list":
                    if (args.Length != 1) break;
                    Write(store.Access(data => data.Items.Select(row => new
                    {
                        id = row.Id, text = row.Text, status = row.Status,
                        due = row.DueUtc.ToLocalTime().ToString("o"), detail = row.Detail
                    }).ToArray(), false));
                    return 0;
                case "--add":
                case "--edit":
                    if (args.Length != (args[0] == "--add" ? 3 : 4)) break;
                    DateTimeOffset due;
                    string when = args[args.Length - 2];
                    if (!DateTimeOffset.TryParseExact(when, "yyyy-MM-dd'T'HH:mmzzz", CultureInfo.InvariantCulture,
                            DateTimeStyles.None, out due))
                        throw new ArgumentException("时间格式为 yyyy-MM-ddTHH:mm+08:00，请提供明确时区。");
                    if (!IsRunning()) throw new InvalidOperationException("请先启动全局提醒托盘程序。");
                    if (!store.Ready()) throw new InvalidOperationException("请先在程序设置中填写 PushPlus 令牌。");
                    var item = store.Set(args[0] == "--edit" ? args[1] : null, args.Last(), due.UtcDateTime);
                    Write(new { ok = true, id = item.Id, due = due.ToString("o"), channel = "PushPlus App", status = item.Status });
                    return 0;
                case "--cancel":
                    if (args.Length != 2) break;
                    store.Cancel(args[1]);
                    Write(new { ok = true, id = args[1], status = "已取消" });
                    return 0;
                case "--help":
                    if (args.Length != 1) break;
                    Write(new { commands = new[] { "--status", "--list", "--add 时间 内容", "--edit 编号 时间 内容", "--cancel 编号" },
                        time_format = "yyyy-MM-ddTHH:mm+08:00", channel = "PushPlus App" });
                    return 0;
            }
            throw new ArgumentException("可用命令为 --status、--list、--add 时间 内容、--edit 编号 时间 内容、--cancel 编号。");
        }

        private static bool IsRunning()
        {
            try
            {
                using (var mutex = Mutex.OpenExisting(TrayMutex))
                {
                    try { if (!mutex.WaitOne(0)) return true; }
                    catch (AbandonedMutexException) { }
                    mutex.ReleaseMutex();
                    return false;
                }
            }
            catch (WaitHandleCannotBeOpenedException) { return false; }
        }

        private static bool? RunningStatus()
        {
            try { return IsRunning(); }
            catch (UnauthorizedAccessException) { return null; }
            catch (System.Security.SecurityException) { return null; }
        }

        private static void Write(object value)
        {
            var bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(value) + "\n");
            using (var output = Console.OpenStandardOutput()) output.Write(bytes, 0, bytes.Length);
        }
    }

}
