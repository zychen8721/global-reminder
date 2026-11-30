using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using GlobalReminder;

internal static class Verification
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool AreDpiAwarenessContextsEqual(IntPtr first, IntPtr second);
    static void Check(bool value, string name) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); }
    static T Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T) return (T)root;
        for (int i=0; i<VisualTreeHelper.GetChildrenCount(root); i++) { var found=Find<T>(VisualTreeHelper.GetChild(root,i)); if(found!=null)return found; }
        return null;
    }
    static TextBlock FindText(DependencyObject root, string value)
    {
        var text = root as TextBlock;
        if (text != null && text.Text == value) return text;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var found = FindText(VisualTreeHelper.GetChild(root,index), value);
            if (found != null) return found;
        }
        return null;
    }
    static Button ButtonIn(DependencyObject root, string label)
    {
        var button=root as Button; if(button!=null && Equals(button.Content,label))return button;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var found=ButtonIn(VisualTreeHelper.GetChild(root,i),label);if(found!=null)return found;}
        return null;
    }
    static void Render(Window window,string file,double scale)
    {
        window.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth*scale),(int)Math.Ceiling(window.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using(var stream=File.Create(file))encoder.Save(stream);
    }
    static void CheckTrayBadgeWindows()
    {
        var now = new DateTime(2026, 1, 1, 23, 30, 0, DateTimeKind.Utc);
        var reminders = new[]
        {
            new Reminder { DueUtc = now.AddTicks(-1), Status = "待发送" },
            new Reminder { DueUtc = now, Status = "待发送" },
            new Reminder { DueUtc = now.AddHours(24), Status = "待发送" },
            new Reminder { DueUtc = now.AddHours(24).AddTicks(1), Status = "待发送" },
            new Reminder { DueUtc = now.AddDays(3), Status = "待发送" },
            new Reminder { DueUtc = now.AddDays(3).AddTicks(1), Status = "待发送" },
            new Reminder { DueUtc = now.AddDays(7), Status = "待发送" },
            new Reminder { DueUtc = now.AddDays(7).AddTicks(1), Status = "待发送" },
            new Reminder { DueUtc = now.AddMinutes(10), Status = "恢复待确认" },
            new Reminder { DueUtc = now.AddMinutes(10), Status = "已取消" }
        };
        var counts = TrayBadgeCounts.FromReminders(reminders, now);
        Check(counts.Within24Hours == 2 && counts.Within3Days == 4 && counts.Within7Days == 6,
            "tray counts use cumulative rolling windows with inclusive cutoffs");
        var later = TrayBadgeCounts.FromReminders(reminders, now.AddDays(1).AddTicks(1));
        Check(later.Within24Hours == 1 && later.Within3Days == 3 && later.Within7Days == 5,
            "tray counts update as time passes without a data change");
    }
    static void CheckRemainingTime()
    {
        var now = new DateTime(2026, 1, 1, 23, 30, 0, DateTimeKind.Utc);
        Check(ReminderRow.FormatRemaining(now, now) == "已到提醒时间" &&
            ReminderRow.FormatRemaining(now.AddSeconds(30), now) == "1 分钟内" &&
            ReminderRow.FormatRemaining(now.AddMinutes(25), now) == "25 分钟后" &&
            ReminderRow.FormatRemaining(now.AddHours(1), now) == "1 小时后" &&
            ReminderRow.FormatRemaining(now.AddHours(23), now) == "23 小时后" &&
            ReminderRow.FormatRemaining(now.AddHours(24), now) == "1 天后" &&
            ReminderRow.FormatRemaining(now.AddDays(5), now) == "5 天后",
            "relative times handle minutes, hours, days and elapsed reminders");
        var row = new ReminderRow { Item = new Reminder { DueUtc = now.AddHours(1), Status = "待发送" } };
        int notifications = 0;
        row.PropertyChanged += (sender, e) => { if (e.PropertyName == "RemainingLabel") notifications++; };
        row.RefreshRemaining(now);
        row.RefreshRemaining(now.AddMinutes(2));
        Check(row.RemainingLabel == "58 分钟后" && notifications == 2,
            "countdown notifies bindings when time passes without changing the reminder");
        row.Item.Status = "已提交";
        row.RefreshRemaining(now);
        Check(row.RemainingLabel == "", "history records have no future countdown");
    }
    [STAThread]
    static int Main(string[] args)
    {
        Console.OutputEncoding=new System.Text.UTF8Encoding(false);
        AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges",false);
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        int result=1;
        app.Startup+=async (s,e)=>
        {
            ReminderWindow window=null;
            try
            {
                CheckTrayBadgeWindows();
                CheckRemainingTime();
                string folder=args[0];
                var store=new Store(Path.Combine(folder,"reminders.json"));
                store.SaveToken("isolated-test-token");
                var original=store.Set(null,"跟进模具图纸确认（界面测试）",DateTime.UtcNow.AddDays(1));
                store.Set(null,"整理下一版报价（界面测试）",DateTime.UtcNow.AddDays(2));
                Check(new Store(Path.Combine(folder,"reminders.json")).Ready(),"existing encrypted token readable");
                int sends=0;var entered=new TaskCompletionSource<bool>();
                Func<string,string,string,Delivery> sender=(token,title,text)=>{Interlocked.Increment(ref sends);entered.TrySetResult(true);Thread.Sleep(2800);return new Delivery("已提交","测试通道已受理");};
                window=new ReminderWindow(store,false,sender);window.Show();
                Check(AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(new System.Windows.Interop.WindowInteropHelper(window).Handle),new IntPtr(-4)),"window uses PerMonitorV2 DPI awareness");
                await window.StartAsync(false);
                Check(window.Control<ListBox>("Items").Items.Count==2,"existing reminders loaded");
                var firstRow = (ReminderRow)window.Control<ListBox>("Items").Items[0];
                Check(firstRow.RemainingLabel.EndsWith("小时后") &&
                    window.Control<TextBlock>("NextTime").Text.Contains(firstRow.RemainingLabel),
                    "list and next reminder display relative time");
                window.UpdateLayout();
                var displayedRow = (ListBoxItem)window.Control<ListBox>("Items").ItemContainerGenerator.ContainerFromIndex(0);
                var countdown = FindText(displayedRow, firstRow.RemainingLabel);
                Check(countdown != null, "countdown binding renders in the reminder time column");
                var statusLabel = FindText(displayedRow, firstRow.Status);
                var statusBadge = statusLabel == null ? null : VisualTreeHelper.GetParent(statusLabel) as Border;
                Check(statusBadge != null, "pending row renders the status badge beside its two-line due date");
                var dueCell = (FrameworkElement)VisualTreeHelper.GetParent(countdown);
                Check(Math.Abs(statusBadge.ActualHeight - dueCell.ActualHeight) <= 1,
                    "status badge keeps its original height beside the two-line due date");
                // The natural text height excludes space a stretched label may leave below its text.
                var textCenter = statusLabel.TranslatePoint(
                    new Point(statusLabel.DesiredSize.Width / 2, statusLabel.DesiredSize.Height / 2), statusBadge);
                Check(Math.Abs(textCenter.X - statusBadge.ActualWidth / 2) <= 1 &&
                    Math.Abs(textCenter.Y - statusBadge.ActualHeight / 2) <= 1,
                    "status text is centered in the badge beside a two-line due date");
                firstRow.RefreshRemaining(DateTime.UtcNow.AddHours(23));
                window.UpdateLayout();
                Check(countdown.Text == firstRow.RemainingLabel && countdown.Text.EndsWith("分钟后"),
                    "visible countdown changes without rebuilding the list");
                await window.RefreshAsync();
                var trayField = typeof(ReminderWindow).GetField("tray", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var tray = (System.Windows.Forms.NotifyIcon)trayField.GetValue(window);
                Check(tray.Text == "全局提醒 · 24小时内 1 · 3天内 2 · 7天内 2" && tray.Icon.Width == 64,
                    "tray icon and tooltip show all three time windows");
                using (var badge = tray.Icon.ToBitmap()) badge.Save(Path.Combine(folder, "tray-badge.png"));
                Render(window,Path.Combine(folder,"main-100.png"),1);
                Render(window,Path.Combine(folder,"main-150.png"),1.5);
                Render(window,Path.Combine(folder,"main-200.png"),2);
                window.Width=760;window.Height=520;window.UpdateLayout();Render(window,Path.Combine(folder,"main-small.png"),1);
                var add=window.Control<Button>("Add");var position=add.TranslatePoint(new Point(0,0),window);
                Check(add.ActualHeight>=40 && position.X>=0 && position.X+add.ActualWidth<=window.ActualWidth,"minimum width layout");window.Width=1000;window.Height=720;
                int beats=0;var heartbeat=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(20)};heartbeat.Tick+=(a,b)=>beats++;heartbeat.Start();
                var held=new TaskCompletionSource<bool>();
                var hold=Task.Run(()=>store.Access(data=>{held.SetResult(true);Thread.Sleep(1800);return true;},false));
                await held.Task;
                int before=beats;var refresh=window.RefreshAsync();
                await Task.Delay(350);
                Check(beats-before>=5&&!refresh.IsCompleted,"UI responsive while data mutex locked");
                await hold;await refresh;
                // Open a real editor while storage is locked; double save must produce one record.
                held=new TaskCompletionSource<bool>();hold=Task.Run(()=>store.Access(data=>{held.SetResult(true);Thread.Sleep(1400);return true;},false));await held.Task;
                var editorDone=new TaskCompletionSource<bool>();
                window.Dispatcher.BeginInvoke((Action)(()=>
                {
                    var dialog=window.OwnedWindows.Cast<Window>().OfType<ReminderDialog>().Single();
                    dialog.Closed+=(a,b)=>editorDone.TrySetResult(true);
                    var boxes=dialog.Body.Children.OfType<TextBox>().ToArray();boxes.Single().Text="保存响应测试";
                    Render(dialog,Path.Combine(folder,"editor.png"),1.5);
                    var save=ButtonIn(dialog,"保存提醒");save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(dialog.Busy,"save shows busy state");
                }),DispatcherPriority.Background);
                before=beats;window.Control<Button>("Add").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await editorDone.Task;await hold;await window.RefreshAsync();
                Check(beats-before>10,"editor remains responsive during blocked save");
                Check(await Task.Run(()=>store.Access(d=>d.Items.Count(x=>x.Text=="保存响应测试"),false))==1,"double click saves once");
                // The settings dialog is shown immediately, then populates asynchronously.
                window.Dispatcher.BeginInvoke((Action)(async ()=>
                {
                    var dialog=window.OwnedWindows.Cast<Window>().OfType<ReminderDialog>().Single();
                    await Task.Delay(250);Render(dialog,Path.Combine(folder,"settings.png"),1.5);dialog.Close();
                }),DispatcherPriority.Background);
                window.Control<Button>("Settings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                string backupDirectory = Path.Combine(folder, "backup-only");
                var backupFinished = new TaskCompletionSource<bool>();
                window.Dispatcher.BeginInvoke((Action)(async ()=>
                {
                    var dialog = window.OwnedWindows.Cast<Window>().OfType<ReminderDialog>().Single();
                    try
                    {
                        await Task.Delay(200);
                        var backup = ButtonIn(dialog, "仅备份提醒");
                        Check(backup != null && ButtonIn(dialog, "选择备份文件夹…") != null &&
                            ButtonIn(dialog, "迁到此处") != null && ButtonIn(dialog, "从副本恢复") != null,
                            "storage dialog exposes backup-only, migration and restore");
                        var destination = dialog.Body.Children.OfType<TextBox>().Single();
                        destination.Text = @"C:\Example\Reminders";
                        Render(dialog, Path.Combine(folder, "storage.png"), 1.5);
                        destination.Text = backupDirectory;
                        backup.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        for (int attempt = 0; dialog.Busy && attempt < 100; attempt++) await Task.Delay(30);
                        Check(!dialog.Busy && File.Exists(PortableBackup.BackupPath(backupDirectory)) &&
                            !Directory.EnumerateFiles(backupDirectory, "*.exe", SearchOption.AllDirectories).Any(),
                            "backup-only button writes the recovery data without copying the app");
                        backupFinished.TrySetResult(true);
                    }
                    catch (Exception error) { backupFinished.TrySetException(error); }
                    finally
                    {
                        if (dialog.Busy) dialog.SetBusy(false, dialog.Feedback.Text);
                        dialog.Close();
                    }
                }),DispatcherPriority.Background);
                window.Control<Button>("Storage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await backupFinished.Task;
                await Task.Run(()=>store.Access(d=>{d.Items.Single(x=>x.Id==original.Id).DueUtc=DateTime.UtcNow.AddMinutes(-1);return true;},true));
                before=beats;await window.RefreshAsync();await entered.Task;await Task.Delay(400);
                Check(beats-before>=5,"UI responsive during slow push");
                window.WindowState=WindowState.Minimized;await Task.Delay(150);
                Check(!window.IsVisible&&!window.ShowInTaskbar,"minimize to tray");
                await Task.Delay(3000);await window.RefreshAsync();
                Check(sends==1,"hidden scheduler sends once");
                Check(tray.Text == "全局提醒 · 24小时内 1 · 3天内 2 · 7天内 2",
                    "tray count decreases after sending with the window hidden");
                window.OpenWindow();window.Control<Button>("HistoryTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(window.Control<ListBox>("Items").Items.Count==1,"history tab contains submitted record");
                window.Control<ListBox>("Items").SelectedIndex=0;Render(window,Path.Combine(folder,"history.png"),1);
                window.Close();Check(!window.IsVisible&&!window.ShowInTaskbar,"close to tray");
                Check(await Task.Run(()=>store.Access(d=>d.Items.Single(x=>x.Id==original.Id).Status,false))=="已提交","submission persisted");
                await Task.Run(()=>store.Access(d=>{d.Items.Add(new Reminder {Id="restored",Text="待核对的恢复提醒",DueUtc=DateTime.UtcNow.AddDays(1),Status="恢复待确认"});return true;},true));
                window.OpenWindow();await window.RefreshAsync();window.Control<Button>("PendingTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var restored=window.Control<ListBox>("Items").Items.Cast<ReminderRow>().Single(r=>r.Item.Id=="restored");
                window.Control<ListBox>("Items").SelectedItem=restored;
                Check(window.Control<Button>("Edit").IsEnabled && window.Control<Button>("Cancel").IsEnabled,"restored reminder is visible and editable while held");
                Check(tray.Text == "全局提醒 · 24小时内 1 · 3天内 2 · 7天内 2",
                    "held reminder does not increase the tray count");
                var activeIds = store.Access(data => data.Items.Where(row => row.Status == "待发送").Select(row => row.Id).ToArray(), false);
                window.HideToTray();
                foreach (string id in activeIds) store.Cancel(id);
                store.Set(null, "七天以后的提醒", DateTime.UtcNow.AddDays(8));
                await window.RefreshAsync();
                Check(tray.Text == "全局提醒" && tray.Icon.Width != 64,
                    "no reminders in the next seven days restores the original tray icon");
                window.OpenWindow();
                Render(window,Path.Combine(folder,"restored.png"),1);
                window.Dispose();
                var previewStore = new Store(Path.Combine(folder,"relative-preview.json"));
                previewStore.SaveToken("isolated-preview-token");
                previewStore.Set(null, "确认会议安排", DateTime.UtcNow.AddMinutes(25));
                previewStore.Set(null, "整理项目资料", DateTime.UtcNow.AddHours(3).AddMinutes(15));
                previewStore.Set(null, "检查下周计划", DateTime.UtcNow.AddDays(5).AddHours(1));
                window = new ReminderWindow(previewStore, false, sender);
                window.Show();
                await window.StartAsync(false);
                Render(window,Path.Combine(folder,"relative-main.png"),1);
                window.Width=760;window.Height=520;
                Render(window,Path.Combine(folder,"relative-small.png"),1);
                heartbeat.Stop();result=0;
            }
            catch(Exception error){Console.WriteLine(error.ToString());}
            finally{if(window!=null)window.Dispose();app.Shutdown();}
        };
        app.Run();return result;
    }
}
