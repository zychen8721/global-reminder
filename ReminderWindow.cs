using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: AssemblyVersion("2.4.4.0")]
[assembly: AssemblyFileVersion("2.4.4.0")]

namespace GlobalReminder
{
    internal sealed class ReminderRow : INotifyPropertyChanged
    {
        internal Reminder Item;
        private string remainingLabel = "";
        public event PropertyChangedEventHandler PropertyChanged;
        public string Text { get { return Item.Text; } }
        public string Status { get { return Item.Status; } }
        public string DueLabel { get { return Item.DueUtc.ToLocalTime().ToString("MM-dd  HH:mm"); } }
        public string RemainingLabel { get { return remainingLabel; } }
        public string StatusBackground { get { return Status == "待发送" ? "#E2F2EB" : Status == "已提交" ? "#E8EFF8" : Status == "已取消" ? "#F0F2F4" : "#FFF0DA"; } }
        public string StatusForeground { get { return Status == "待发送" ? "#20634D" : Status == "已提交" ? "#345D89" : Status == "已取消" ? "#516773" : "#875014"; } }

        internal static string FormatRemaining(DateTime dueUtc, DateTime nowUtc)
        {
            TimeSpan remaining = dueUtc - nowUtc;
            if (remaining <= TimeSpan.Zero) return "已到提醒时间";
            if (remaining.TotalMinutes < 1) return "1 分钟内";
            if (remaining.TotalHours < 1)
                return Math.Ceiling(remaining.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " 分钟后";
            if (remaining.TotalDays < 1)
                return Math.Floor(remaining.TotalHours).ToString(CultureInfo.InvariantCulture) + " 小时后";
            return Math.Floor(remaining.TotalDays).ToString(CultureInfo.InvariantCulture) + " 天后";
        }

        internal void RefreshRemaining(DateTime nowUtc)
        {
            string label = Status == "待发送" || Status == "恢复待确认"
                ? FormatRemaining(Item.DueUtc, nowUtc) : "";
            if (label == remainingLabel) return;
            remainingLabel = label;
            var changed = PropertyChanged;
            if (changed != null) changed(this, new PropertyChangedEventArgs("RemainingLabel"));
        }
    }

    internal sealed class ReminderSnapshot
    {
        internal Reminder[] Items;
        internal bool Ready;
        internal string Key;
        internal string RecoveryDirectory;
    }

    internal sealed partial class ReminderWindow : Window, IDisposable
    {
        private readonly Store store;
        private readonly Grid root;
        private readonly Forms.NotifyIcon tray;
        private readonly System.Drawing.Icon baseIcon;
        private System.Drawing.Icon badgeIcon;
        private TrayBadgeCounts badgeCounts;
        private readonly DispatcherTimer tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        private readonly Func<string, string, string, Delivery> deliver;
        private ReminderSnapshot snapshot;
        private string renderedKey;
        private bool history;
        private bool refreshing;
        private bool refreshAgain;
        private bool sending;
        private bool initialized;
        private bool initializing;
        private bool disposed;
        private bool exiting;
        private bool maintenance;
        private int operations;

        internal ReminderWindow(Store store, bool hiddenOnStart,
            Func<string, string, string, Delivery> deliver = null)
        {
            this.store = store;
            this.deliver = deliver ?? PushPlus.Send;
            var theme = (ResourceDictionary)LoadResource("Theme.xaml");
            Resources.MergedDictionaries.Add(theme);
            if (!Application.Current.Resources.Contains("Primary")) Application.Current.Resources.MergedDictionaries.Add(theme);
            Style = (Style)Resources[typeof(Window)];
            Title = "全局提醒";
            double availableWidth = Math.Max(640, SystemParameters.WorkArea.Width - 24);
            double availableHeight = Math.Max(420, SystemParameters.WorkArea.Height - 24);
            Width = Math.Min(1000, availableWidth); Height = Math.Min(720, availableHeight);
            MinWidth = Math.Min(720, availableWidth); MinHeight = Math.Min(520, availableHeight);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = !hiddenOnStart;
            root = (Grid)LoadResource("Main.xaml");
            Content = root;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Logo.png"))
            {
                var logo = new System.Windows.Media.Imaging.BitmapImage();
                logo.BeginInit();
                logo.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                logo.StreamSource = stream;
                logo.EndInit();
                logo.Freeze();
                Control<Image>("AppLogo").Source = logo;
            }
            baseIcon = System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath) ?? (System.Drawing.Icon)System.Drawing.SystemIcons.Application.Clone();
            Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(baseIcon.Handle, Int32Rect.Empty,
                System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("打开全局提醒", null, (s, e) => Dispatcher.Invoke((Action)OpenWindow));
            menu.Items.Add("新建提醒", null, (s, e) => Dispatcher.Invoke((Action)(() => { OpenWindow(); EditReminder(null); })));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出后台", null, (s, e) => Dispatcher.Invoke((Action)Quit));
            tray = new Forms.NotifyIcon { Icon = baseIcon, Text = "全局提醒", Visible = true, ContextMenuStrip = menu };
            tray.DoubleClick += (s, e) => Dispatcher.Invoke((Action)OpenWindow);
            Control<Button>("Add").Click += (s, e) => EditReminder(null);
            Control<Button>("Settings").Click += (s, e) => ShowSettings();
            Control<Button>("Storage").Click += (s, e) => ShowPortability();
            Control<Button>("Edit").Click += (s, e) => { var row = Selected(); if (row != null) EditReminder(row.Item); };
            Control<Button>("Cancel").Click += async (s, e) => await CancelReminderAsync();
            Control<Button>("PendingTab").Click += (s, e) => SetTab(false);
            Control<Button>("HistoryTab").Click += (s, e) => SetTab(true);
            Control<ListBox>("Items").SelectionChanged += (s, e) => UpdateSelection();
            Control<ListBox>("Items").MouseDoubleClick += (s, e) => { var row = Selected(); if (row != null && Editable(row.Status)) EditReminder(row.Item); };
            Closing += (s, e) => { if (!exiting) { e.Cancel = true; HideToTray(); } };
            StateChanged += (s, e) => { if (WindowState == WindowState.Minimized) HideToTray(); };
            IsVisibleChanged += (s, e) => { if (IsVisible && snapshot != null) Render(); };
            tick.Tick += async (s, e) => await RefreshAsync();
        }

        private static object LoadResource(string name)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return XamlReader.Load(stream);
        }

        internal T Control<T>(string name) where T : FrameworkElement { return (T)root.FindName(name); }

        internal async Task StartAsync(bool registerStartup)
        {
            if (initializing || initialized || disposed) return;
            initializing = true;
            operations++;
            try
            {
                await Task.Run(() =>
                {
                    store.Recover();
                    if (registerStartup)
                    {
                        try { Program.InitializeStartup(store); }
                        catch (System.Security.SecurityException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                });
                if (disposed) return;
                initialized = true;
                await RefreshAsync();
            }
            catch (Exception) { Control<TextBlock>("Detail").Text = "读取提醒失败，将自动重试。请检查本机数据权限。"; }
            finally { initializing = false; operations--; }
            if (!disposed) tick.Start();
        }

        internal async Task RefreshAsync()
        {
            if (disposed) return;
            if (!initialized)
            {
                if (!initializing) { tick.Stop(); await StartAsync(false); }
                return;
            }
            if (refreshing) { refreshAgain = true; return; }
            refreshing = true;
            try
            {
                var fresh = await Task.Run(() => store.Access(data =>
                {
                    var result = new ReminderSnapshot
                    {
                        Items = data.Items.OrderBy(row => row.Status == "待发送" ? 0 : 1)
                            .ThenBy(row => row.Status == "待发送" ? row.DueUtc.Ticks : -row.DueUtc.Ticks).ToArray(),
                        Ready = !String.IsNullOrEmpty(Store.ReadToken(data)),
                        RecoveryDirectory = data.RecoveryDirectory
                    };
                    result.Key = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(result.Items) + result.Ready;
                    return result;
                }, false));
                if (disposed) return;
                snapshot = fresh;
                UpdateTrayBadge(TrayBadgeCounts.FromReminders(fresh.Items, DateTime.UtcNow));
                if (IsVisible) Render();
                if (!maintenance && !sending && fresh.Ready && fresh.Items.Any(row => row.Status == "待发送" && row.DueUtc <= DateTime.UtcNow))
                    SendDueAsync();
            }
            catch (Exception) { if (!disposed) Control<TextBlock>("Detail").Text = "正在等待提醒数据，稍后自动重试。窗口可继续操作。"; }
            finally { refreshing = false; }
            if (refreshAgain && !disposed) { refreshAgain = false; await RefreshAsync(); }
        }

        private async void SendDueAsync()
        {
            sending = true;
            try { await Task.Run(() => store.Dispatch(DateTime.UtcNow, deliver)); }
            catch (Exception) { if (!disposed) Control<TextBlock>("Detail").Text = "发送记录更新失败，请在 PushPlus 核对本次提醒。"; }
            finally { sending = false; }
            if (!disposed) await RefreshAsync();
        }

        private void UpdateTrayBadge(TrayBadgeCounts counts)
        {
            if (counts.Equals(badgeCounts)) return;

            if (!counts.ForIcon().Equals(badgeCounts.ForIcon()))
            {
                var nextBadge = counts.Within7Days == 0 ? null : TrayBadge.Create(baseIcon, counts);
                var previousBadge = badgeIcon;
                try { tray.Icon = nextBadge ?? baseIcon; }
                catch { if (nextBadge != null) nextBadge.Dispose(); throw; }
                badgeIcon = nextBadge;
                if (previousBadge != null) previousBadge.Dispose();
            }

            tray.Text = counts.Within7Days == 0 ? "全局提醒" : String.Format(
                "全局提醒 · 24小时内 {0} · 3天内 {1} · 7天内 {2}",
                counts.Within24Hours, counts.Within3Days, counts.Within7Days);
            badgeCounts = counts;
        }

        private void Render()
        {
            if (snapshot == null) return;
            DateTime nowUtc = DateTime.UtcNow;
            Control<TextBlock>("Channel").Text = snapshot.Ready ? "通过 PushPlus App 推送" : "PushPlus App 待配置，请打开推送设置";
            var next = snapshot.Items.FirstOrDefault(row => row.Status == "待发送");
            Control<TextBlock>("NextLabel").Text = next == null ? "接下来" : "下一条提醒";
            Control<TextBlock>("NextTime").Text = next == null ? "暂时没有待发提醒" :
                next.DueUtc.ToLocalTime().ToString("MM月dd日   HH:mm") + " · " + ReminderRow.FormatRemaining(next.DueUtc, nowUtc);
            Control<TextBlock>("NextText").Text = next == null ? "安排下一件需要跟进的事" : next.Text;
            Control<TextBlock>("NextText").ToolTip = next == null ? null : next.Text;
            Control<TextBlock>("Footer").Text = store.BackupError ?? (String.IsNullOrWhiteSpace(snapshot.RecoveryDirectory)
                ? "关闭窗口后继续在托盘运行 · 可在右侧设置 OneDrive 恢复副本"
                : "本机运行 · 恢复副本已配置 · 云端同步状态请在 OneDrive 查看");
            int pending = snapshot.Items.Count(row => Editable(row.Status));
            Control<Button>("PendingTab").Content = "待提醒  " + pending;
            Control<Button>("HistoryTab").Content = "历史记录  " + (snapshot.Items.Length - pending);
            Control<Button>("PendingTab").Style = (Style)Resources[history ? "SectionTab" : "SectionTabActive"];
            Control<Button>("HistoryTab").Style = (Style)Resources[history ? "SectionTabActive" : "SectionTab"];
            string key = snapshot.Key + history;
            if (renderedKey != key)
            {
                var selected = Selected();
                var rows = snapshot.Items.Where(row => history ? !Editable(row.Status) : Editable(row.Status))
                    .Select(row => new ReminderRow { Item = row }).ToArray();
                var list = Control<ListBox>("Items");
                list.ItemsSource = rows;
                if (selected != null) list.SelectedItem = rows.FirstOrDefault(row => row.Item.Id == selected.Item.Id);
                Control<StackPanel>("Empty").Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                Control<TextBlock>("EmptyTitle").Text = history ? "还没有提醒记录" : "还没有待发提醒";
                Control<TextBlock>("EmptyHint").Text = history ? "提交、失败和取消的记录会保存在这里。" : "点「新建提醒」，安排下一件事。";
                renderedKey = key;
            }
            foreach (var row in Control<ListBox>("Items").Items.Cast<ReminderRow>())
                row.RefreshRemaining(nowUtc);
            UpdateSelection();
        }

        private void SetTab(bool value) { history = value; Render(); }
        private ReminderRow Selected() { return Control<ListBox>("Items").SelectedItem as ReminderRow; }
        private static bool Editable(string status) { return status == "待发送" || status == "恢复待确认"; }
        private void UpdateSelection()
        {
            var row = Selected();
            Control<Button>("Edit").IsEnabled = Control<Button>("Cancel").IsEnabled = operations == 0 && row != null && Editable(row.Status);
            Control<TextBlock>("Detail").Text = row == null ? "" : row.Text + "\n" +
                "提醒时间  " + row.Item.DueUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm") +
                (row.Item.AttemptUtc == default(DateTime) ? "" : "    提交时间  " + row.Item.AttemptUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")) +
                "    " + (row.Item.Detail ?? row.Status);
        }

        private void EditReminder(Reminder item)
        {
            var dialog = new ReminderDialog(this, item == null ? "新建提醒" : "编辑提醒", 510);
            var local = item == null ? DateTime.Now.AddMinutes(10) : item.DueUtc.ToLocalTime();
            dialog.AddLabel("提醒日期和时间");
            var date = new DatePicker { SelectedDate = local.Date, Height = 40, Width = 245, FontSize = 15 };
            var time = new TextBox { Text = local.ToString("HH:mm"), Width = 130, Margin = new Thickness(12, 0, 0, 0), MaxLength = 5 };
            AutomationProperties.SetName(date, "提醒日期");
            AutomationProperties.SetName(time, "提醒时间，小时冒号分钟");
            var when = new StackPanel { Orientation = Orientation.Horizontal };
            when.Children.Add(date); when.Children.Add(time); dialog.Body.Children.Add(when);
            dialog.AddHint("使用 Windows 本地时区  " + TimeZoneInfo.Local.DisplayName);
            dialog.AddLabel("到时提醒我");
            var message = new TextBox { Text = item == null ? "" : item.Text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                Height = 122, MaxLength = 500, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            AutomationProperties.SetName(message, "提醒内容");
            dialog.Body.Children.Add(message);
            dialog.AddHint("通过 PushPlus App 推送。电脑恢复运行后会补发错过的提醒。");
            var save = dialog.AddButton("保存提醒", true);
            var cancel = dialog.AddButton("返回", false);
            cancel.Click += (s, e) => dialog.Close();
            save.Click += async (s, e) =>
            {
                if (dialog.Busy) return;
                TimeSpan parsed;
                if (!date.SelectedDate.HasValue || !TimeSpan.TryParseExact(time.Text.Trim(), "hh\\:mm", CultureInfo.InvariantCulture, out parsed))
                { dialog.Feedback.Text = "请选择日期，时间按 14:00 的格式填写。"; return; }
                var due = DateTime.SpecifyKind(date.SelectedDate.Value.Date + parsed, DateTimeKind.Unspecified);
                if (TimeZoneInfo.Local.IsInvalidTime(due) || TimeZoneInfo.Local.IsAmbiguousTime(due))
                { dialog.Feedback.Text = "这个时间处于时区切换时段，请选择另一时间。"; return; }
                string content = message.Text;
                dialog.SetBusy(true, "正在保存…"); operations++;
                try
                {
                    await Task.Run(() => store.Set(item == null ? null : item.Id, content, due.ToUniversalTime()));
                    dialog.SetBusy(false, "已保存"); dialog.Close();
                    await RefreshAsync();
                }
                catch (Exception ex) { dialog.SetBusy(false, FriendlyError(ex, "保存失败，请稍后重试。")); }
                finally { operations--; UpdateSelection(); }
            };
            dialog.Loaded += (s, e) => message.Focus();
            dialog.ShowDialog();
        }

        private async Task CancelReminderAsync()
        {
            var selected = Selected();
            if (selected == null || operations > 0) return;
            if (MessageBox.Show(this, "取消这条提醒？\n\n" + selected.Text, "取消提醒", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            operations++; UpdateSelection();
            Control<TextBlock>("Detail").Text = "正在取消…";
            try { await Task.Run(() => store.Cancel(selected.Item.Id)); await RefreshAsync(); }
            catch (Exception ex) { Control<TextBlock>("Detail").Text = FriendlyError(ex, "取消失败，请稍后重试。"); }
            finally { operations--; UpdateSelection(); }
        }

        private void ShowSettings()
        {
            var dialog = new ReminderDialog(this, "推送设置", 500);
            dialog.AddLabel("PushPlus 令牌");
            var token = new PasswordBox { MaxLength = 256 };
            AutomationProperties.SetName(token, "PushPlus 令牌");
            dialog.Body.Children.Add(token);
            var hint = dialog.AddHint("正在读取当前设置…");
            var startup = new CheckBox { Content = "登录 Windows 后自动在托盘启动", Margin = new Thickness(0, 18, 0, 8), IsEnabled = false };
            dialog.Body.Children.Add(startup);
            dialog.AddHint("令牌加密保存在当前 Windows 用户账户下。");
            var save = dialog.AddButton("保存设置", true);
            var test = dialog.AddButton("发送测试", false);
            save.IsEnabled = test.IsEnabled = false;
            bool? startupStatus = null;
            bool ready = false;
            bool loaded = false;
            dialog.Loaded += async (s, e) =>
            {
                try
                {
                    var settings = await Task.Run(() => new { Ready = store.Ready(), Startup = Program.StartupStatus() });
                    if (!dialog.IsVisible) return;
                    ready = settings.Ready; startupStatus = settings.Startup; loaded = true;
                    hint.Text = ready ? "已配置。留空即可继续使用原令牌。" : "填写 PushPlus 账户中的发送令牌。";
                    startup.IsChecked = startupStatus == true; startup.IsEnabled = true;
                    save.IsEnabled = test.IsEnabled = true;
                    if (!startupStatus.HasValue) dialog.Feedback.Text = "当前环境无法核对启动项，可勾选后尝试保存。";
                }
                catch (Exception) { if (dialog.IsVisible) dialog.Feedback.Text = "读取设置失败，请关闭此窗口后重试。"; }
            };
            save.Click += async (s, e) =>
            {
                if (!loaded || dialog.Busy) return;
                string value = token.Password; bool autostart = startup.IsChecked == true;
                dialog.SetBusy(true, "正在保存…"); operations++;
                try
                {
                    await Task.Run(() =>
                    {
                        if (!String.IsNullOrWhiteSpace(value)) store.SaveToken(value);
                        if (autostart != startupStatus.GetValueOrDefault()) Program.SetStartup(autostart);
                        if (startupStatus.HasValue || autostart)
                            store.Access(data => { data.StartupInitialized = true; return true; }, true);
                    });
                    dialog.SetBusy(false, "设置已保存"); dialog.Close(); await RefreshAsync();
                }
                catch (Exception) { dialog.SetBusy(false, "设置未全部保存，请检查本机数据和启动项权限。"); }
                finally { operations--; }
            };
            test.Click += async (s, e) =>
            {
                if (!loaded || dialog.Busy) return;
                string entered = token.Password.Trim();
                if (entered.Length == 0 && !ready) { dialog.Feedback.Text = "请先填写 PushPlus 令牌。"; return; }
                dialog.SetBusy(true, "正在提交测试通知…"); operations++;
                try
                {
                    var result = await Task.Run(() => deliver(entered.Length == 0 ? store.Access(Store.ReadToken, false) : entered,
                        "全局提醒测试", "PushPlus App 收件测试"));
                    dialog.SetBusy(false, result.Detail);
                }
                catch (Exception) { dialog.SetBusy(false, "测试请求未能确认，请在 PushPlus 查看记录。"); }
                finally { operations--; }
            };
            dialog.ShowDialog();
        }

        private static string FriendlyError(Exception ex, string fallback)
        { return ex is ArgumentException || ex is InvalidOperationException ? ex.Message : fallback; }

        internal void OpenWindow()
        {
            ShowInTaskbar = true; WindowState = WindowState.Normal; Show(); Activate();
            if (snapshot != null) Render();
        }
        internal void HideToTray() { Hide(); ShowInTaskbar = false; }
        internal void EndSession() { exiting = true; Dispose(); }
        private void Quit()
        {
            if (sending || operations > 0)
            { OpenWindow(); Control<TextBlock>("Detail").Text = "正在保存或提交提醒，完成后即可退出。"; return; }
            exiting = true; Dispose(); Close(); Application.Current.Shutdown();
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; tick.Stop(); tray.Visible = false;
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
            if (badgeIcon != null) badgeIcon.Dispose();
            baseIcon.Dispose();
        }
    }

    internal sealed class ReminderDialog : Window
    {
        internal readonly StackPanel Body = new StackPanel();
        internal readonly TextBlock Feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromRgb(135, 80, 20)), Margin = new Thickness(0, 16, 0, 0) };
        private readonly StackPanel actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        internal bool Busy { get; private set; }

        internal ReminderDialog(Window owner, string title, double width)
        {
            Owner = owner; Resources = owner.Resources; Style = (Style)Resources[typeof(Window)];
            Title = title; Width = width; SizeToContent = SizeToContent.Height; MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 40);
            ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
            var layout = new StackPanel { Margin = new Thickness(28, 20, 28, 24) };
            layout.Children.Add(new TextBlock { Text = title, FontSize = 23, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 20) });
            layout.Children.Add(Body); layout.Children.Add(Feedback); layout.Children.Add(actions);
            Content = new ScrollViewer { Content = layout, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Closing += (s, e) => { if (Busy) { e.Cancel = true; Feedback.Text = "正在处理，请稍候。窗口可以继续移动。"; } };
            PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape && !Busy) Close(); };
        }

        internal void AddLabel(string text)
        { Body.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 9) }); }
        internal TextBlock AddHint(string text)
        {
            var hint = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12,
                Foreground = (Brush)Resources["Muted"], Margin = new Thickness(0, 8, 0, 8) };
            Body.Children.Add(hint); return hint;
        }
        internal Button AddButton(string text, bool primary)
        {
            var button = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0), Style = (Style)Resources[primary ? (object)"Primary" : typeof(Button)] };
            actions.Children.Add(button); return button;
        }
        internal void SetBusy(bool value, string feedback)
        { Busy = value; actions.IsEnabled = !value; Body.IsEnabled = !value; Feedback.Text = feedback; }
    }
}
