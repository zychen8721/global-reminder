using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace GlobalReminder
{
    internal sealed partial class ReminderWindow
    {
        private string SuggestedPortableDirectory()
        {
            if (snapshot != null && !String.IsNullOrWhiteSpace(snapshot.RecoveryDirectory)) return snapshot.RecoveryDirectory;
            string beside = Path.GetDirectoryName(Forms.Application.ExecutablePath);
            if (File.Exists(PortableBackup.BackupPath(beside))) return beside;
            foreach (string variable in new[] { "OneDriveConsumer", "OneDrive", "OneDriveCommercial" })
            {
                string folder = Environment.GetEnvironmentVariable(variable);
                if (!String.IsNullOrWhiteSpace(folder) && Directory.Exists(folder)) return Path.Combine(folder, "应用", "全局提醒");
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "全局提醒");
        }

        private void ShowPortability()
        {
            var dialog = new ReminderDialog(this, "存储与连接", 690);
            dialog.AddLabel("备份文件夹");
            var target = new TextBox { Text = SuggestedPortableDirectory(), TextWrapping = TextWrapping.Wrap };
            dialog.Body.Children.Add(target);
            var browse = new Button { Content = "选择备份文件夹…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,8,0,0) };
            dialog.Body.Children.Add(browse);
            browse.Click += (s,e) => {
                using (var picker = new Forms.FolderBrowserDialog { Description = "选择备份文件夹。需要云端副本时，请选 OneDrive 内的独立文件夹。", ShowNewFolderButton = true })
                {
                    if (Directory.Exists(target.Text)) picker.SelectedPath = target.Text;
                    if (picker.ShowDialog() == Forms.DialogResult.OK) target.Text = picker.SelectedPath;
                }
            };
            dialog.AddHint("「仅备份提醒」会在所选文件夹持续更新提醒记录。程序继续从原路径运行，PushPlus 令牌保存在本机。");
            dialog.AddHint("选 OneDrive 文件夹时，请设为「始终保留在此设备上」。同步进度在 OneDrive 客户端查看。");
            dialog.AddHint("「迁到此处」会复制程序并从新路径启动。「从副本恢复」适用于重装或换电脑：先退出旧电脑的后台，再选备份文件夹恢复，重新填写令牌并核对待发提醒。");
            var connect = new Button { Content = "查看 ChatGPT Work / Codex 连接方法", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,8,0,0) };
            dialog.Body.Children.Add(connect);
            connect.Click += (s,e) => ShowMcpConnection(dialog);
            var move = dialog.AddButton("迁到此处", false);
            var restore = dialog.AddButton("从副本恢复", false);
            var close = dialog.AddButton("返回", false);
            var backupOnly = dialog.AddButton("仅备份提醒", true);
            close.Click += (s,e) => dialog.Close();
            backupOnly.Click += async (s,e) => {
                if (dialog.Busy) return;
                if (sending || operations > 0) { dialog.Feedback.Text = "请等待当前保存或发送完成。"; return; }
                string directory = target.Text.Trim();
                maintenance = true; operations++; dialog.SetBusy(true, "正在保存提醒副本…");
                try
                {
                    await Task.Run(() => PortableBackup.ConfigureRecoveryBackup(store, directory));
                    dialog.SetBusy(false, store.BackupError ?? "提醒备份已启用。提醒变更后会自动更新此文件夹中的副本。");
                    await RefreshAsync();
                }
                catch (Exception ex) { dialog.SetBusy(false, "未启用所选文件夹的备份。" + ex.Message); }
                finally { operations--; maintenance = false; }
            };
            move.Click += async (s,e) => {
                if (dialog.Busy) return;
                if (sending || operations > 0) { dialog.Feedback.Text = "正在保存或发送提醒，请完成后再迁移。"; return; }
                string directory;
                try { directory = Path.GetFullPath(target.Text.Trim()); }
                catch (Exception) { dialog.Feedback.Text = "请填写有效的完整文件夹路径。"; return; }
                maintenance = true; operations++; dialog.SetBusy(true, "正在复制程序、保存恢复副本并更新启动位置…");
                string source = Forms.Application.ExecutablePath;
                try
                {
                    var result = await Task.Run(() => {
                        string executable = PortableBackup.CopyExecutable(source, directory);
                        PortableBackup.ConfigureRecoveryBackup(store, directory);
                        string note = null;
                        try { if (Program.StartupEnabled()) Program.SetStartupExecutable(executable); }
                        catch (Exception) { note = "启动项未更新，请在新位置的程序里重新勾选开机启动。"; }
                        WritePortableGuide(directory, executable);
                        return new { Executable = executable, Note = note };
                    });
                    if (result.Note != null) MessageBox.Show(dialog, result.Note, "程序已复制", MessageBoxButton.OK, MessageBoxImage.Information);
                    if (String.Equals(Path.GetFullPath(source), Path.GetFullPath(result.Executable), StringComparison.OrdinalIgnoreCase))
                    { dialog.SetBusy(false, "恢复副本已启用，原提醒保留。OneDrive 云端同步状态请在其客户端查看。"); await RefreshAsync(); }
                    else
                    {
                        Process.Start(new ProcessStartInfo(result.Executable, "--after-move") {
                            UseShellExecute = true, WorkingDirectory = directory, WindowStyle = ProcessWindowStyle.Hidden });
                        dialog.SetBusy(false, "迁移完成"); dialog.Close();
                        exiting = true; Dispose(); Close(); Application.Current.Shutdown();
                    }
                }
                catch (Exception ex) { dialog.SetBusy(false, "迁移未完成，原提醒仍保留。" + ex.Message); }
                finally { operations--; maintenance = false; }
                if (!disposed) await RefreshAsync();
            };
            restore.Click += async (s,e) => {
                if (dialog.Busy) return;
                if (sending || operations > 0) { dialog.Feedback.Text = "请等待当前保存或发送完成。"; return; }
                if (MessageBox.Show(dialog, "仅在本机提醒列表为空时恢复。\n\n请先停用旧电脑上的发送程序。恢复的待发提醒不会自动发送，需要逐条核对后编辑保存。\n\n继续从所选目录恢复？", "恢复提醒", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
                string directory = target.Text.Trim();
                maintenance = true; operations++; dialog.SetBusy(true, "正在检查并恢复提醒…");
                try
                {
                    int count = await Task.Run(() => PortableBackup.Restore(store, directory));
                    dialog.SetBusy(false, "已恢复 " + count + " 条记录。请配置令牌并核对「恢复待确认」提醒后再启用。");
                    await RefreshAsync();
                }
                catch (Exception ex) { dialog.SetBusy(false, "未恢复：" + ex.Message); }
                finally { operations--; maintenance = false; }
            };
            dialog.ShowDialog();
        }

        private static string McpConfiguration(string executable)
        {
            return "[mcp_servers.global_reminder]\ncommand = " + new JavaScriptSerializer().Serialize(executable) +
                "\nargs = [\"--mcp\"]\nstartup_timeout_sec = 15\n";
        }

        private void ShowMcpConnection(Window owner)
        {
            var dialog = new ReminderDialog(owner, "连接本机 ChatGPT Work / Codex", 650);
            dialog.AddHint("使用当前程序路径在客户端的 MCP 设置中添加本地 STDIO 服务。迁移程序后，请更新客户端里的路径；也可把下面配置加入用户级 .codex/config.toml（不要覆盖其他配置）。");
            var text = new TextBox { Text = McpConfiguration(Forms.Application.ExecutablePath), IsReadOnly = true,
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 130, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            dialog.Body.Children.Add(text);
            dialog.AddHint("工具：查询状态、列出提醒、新增、修改、取消。只管理此程序的提醒，不读取 PushPlus 令牌。注册后在新会话中实测；本界面并不代表已经连通。");
            dialog.AddHint("后台程序需保持运行。此连接仅适用于本机；网页、云端与手机聊天需要另行接入远程 MCP 并核验账户权限。");
            var copy = dialog.AddButton("复制配置", true);
            var back = dialog.AddButton("返回", false);
            copy.Click += (s,e) => { try { Clipboard.SetText(text.Text); dialog.Feedback.Text = "配置已复制，尚未注册或验证连接。"; } catch (Exception) { dialog.Feedback.Text = "剪贴板忙，请稍后再试。"; } };
            back.Click += (s,e) => dialog.Close();
            dialog.ShowDialog();
        }

        private static void WritePortableGuide(string directory, string executable)
        {
            string path = Path.Combine(directory, "使用说明.txt");
            string text = "全局提醒 2.4.6\r\n\r\n" +
                "双击 GlobalReminder.exe。关闭窗口会留在托盘；右键托盘可退出。\r\n" +
                "需要程序留在原位置时，打开「存储与连接」，选择备份文件夹并点「仅备份提醒」。使用 OneDrive 时，把备份文件夹设为始终保留在此设备上，同步进度以 OneDrive 为准。\r\n" +
                "实际调度记录保存在本机 AppData；每次提醒变化会更新本目录恢复副本，不包含 PushPlus 令牌。\r\n" +
                "重装后打开程序 → 存储与连接 → 从副本恢复 → 推送设置重新填写令牌并启用启动项。恢复的待发项要编辑保存后才会启用。\r\n" +
                "请只使用一台电脑负责发送；换电脑前先退出旧端。关机和休眠期间无法准时发送。\r\n\r\n" +
                "本机 MCP：将以下配置加入当前 Codex host 的用户级 .codex/config.toml，保留已有内容。注册后新开会话验收，不能把配置文件存在本目录视为已连接。\r\n" +
                McpConfiguration(executable) + "\r\n网页/手机接入需另外配置，不由 OneDrive 自动实现。\r\n";
            if (!File.Exists(path)) File.WriteAllText(path, text, new UTF8Encoding(false));
        }
    }
}
