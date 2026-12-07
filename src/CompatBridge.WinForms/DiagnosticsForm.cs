using CompatBridge.Core;
using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CompatBridge
{
    internal sealed class DiagnosticsForm : Form
    {
        private readonly TransactionService _service;
        private readonly TextBox _details;
        private readonly Button _recover;

        public DiagnosticsForm(TransactionService service)
        {
            _service = service;
            Text = "诊断与恢复";
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(760, 540);
            MinimumSize = new Size(650, 450);
            Font = new Font("Microsoft YaHei UI", 9F);
            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
            }

            FlowLayoutPanel actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 48,
                Padding = new Padding(10, 9, 0, 0)
            };
            actions.Controls.Add(CreateButton("刷新", RefreshDetails));
            actions.Controls.Add(CreateButton("撤销上次变更", Undo));
            actions.Controls.Add(CreateButton("恢复初始状态", RestoreBaseline));
            _recover = CreateButton("恢复中断操作", RecoverInterrupted);
            _recover.Visible = false;
            actions.Controls.Add(_recover);

            FlowLayoutPanel logActions = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 45,
                Padding = new Padding(10, 5, 0, 0)
            };
            logActions.Controls.Add(CreateButton("打开日志目录", OpenLogs));
            logActions.Controls.Add(CreateButton("更改日志目录", ChangeLogDirectory));
            logActions.Controls.Add(CreateButton("采集网页网络日志", ShowNetworkLogSteps));

            _details = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                BackColor = Color.White,
                Font = new Font("Consolas", 9.5F)
            };
            Controls.Add(_details);
            Controls.Add(logActions);
            Controls.Add(actions);
            Shown += delegate { RefreshDetails(null, EventArgs.Empty); };
        }

        private static Button CreateButton(
            string text,
            EventHandler handler)
        {
            Button button = new Button
            {
                Text = text,
                AutoSize = true,
                Height = 30,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, 8, 0)
            };
            button.Click += handler;
            return button;
        }

        private void RefreshDetails(object sender, EventArgs e)
        {
            try
            {
                EnvironmentStatus status = _service.GetEnvironmentStatus();
                _recover.Visible = status.StatePhase == "Applying";
                StringBuilder text = new StringBuilder();
                text.AppendLine("CompatBridge " + AppInfo.Version);
                text.AppendLine(new string('=', 66));
                text.AppendLine("Windows：      " + status.WindowsVersion);
                text.AppendLine("管理员权限：   " +
                    (status.IsAdministrator ? "是" : "否"));
                text.AppendLine("Edge：         " +
                    (status.EdgeInstalled ? status.EdgeVersion : "未检测到"));
                text.AppendLine("本地记录版本： " +
                    (status.ManagedVersion > 0 ? "v" + status.ManagedVersion : "无"));
                if (!string.IsNullOrEmpty(status.PublishedSiteListValue))
                {
                    text.AppendLine("发布地址：     " + status.PublishedSiteListValue);
                    text.AppendLine("重启 Edge 后，打开 edge://compat/enterprise 核对加载版本。");
                    text.AppendLine("版本较旧时，选择“强制更新”。");
                }
                text.AppendLine("策略冲突：     " +
                    (status.HasBlockingConflict ? "有" : "无"));
                if (status.SupportIssues.Count > 0)
                {
                    text.AppendLine();
                    text.AppendLine("环境问题：");
                    foreach (string issue in status.SupportIssues)
                    {
                        text.AppendLine("  - " + issue);
                    }
                }
                if (status.Conflicts.Count > 0)
                {
                    text.AppendLine();
                    text.AppendLine("冲突：");
                    foreach (string conflict in status.Conflicts)
                    {
                        text.AppendLine("  - " + conflict);
                    }
                }
                text.AppendLine();
                text.AppendLine("数据目录：");
                text.AppendLine("  " + _service.Paths.Root);
                if (_service.Diagnostics != null)
                {
                    _service.RecordDiagnostics("DiagnosticsRefresh");
                    text.AppendLine();
                    text.AppendLine("诊断日志：");
                    text.AppendLine("  " + _service.Diagnostics.FilePath);
                    if (!string.IsNullOrEmpty(_service.Diagnostics.LastError))
                    {
                        text.AppendLine("日志写入失败：" + _service.Diagnostics.LastError);
                    }
                }
                _details.Text = text.ToString();
            }
            catch (Exception error)
            {
                _service.RecordError("DiagnosticsRefresh", error);
                _details.Text = error.ToString();
            }
        }

        private void OpenLogs(object sender, EventArgs e)
        {
            RunLogAction(delegate(DiagnosticLog log)
            {
                _service.RecordDiagnostics("OpenLogs");
                if (!Directory.Exists(log.DirectoryPath))
                {
                    throw new IOException("无法创建日志目录，请选择“更改日志目录”。");
                }
                Process.Start(new ProcessStartInfo(log.DirectoryPath) { UseShellExecute = true });
            });
        }

        private void ChangeLogDirectory(object sender, EventArgs e)
        {
            RunLogAction(delegate(DiagnosticLog log)
            {
                using (FolderBrowserDialog picker = new FolderBrowserDialog())
                {
                    picker.Description = "选择本次运行的日志目录";
                    picker.SelectedPath = log.DirectoryPath;
                    if (picker.ShowDialog(this) != DialogResult.OK) { return; }
                    log.ChangeDirectory(picker.SelectedPath);
                    _service.RecordDiagnostics("LogDirectoryChanged");
                    if (!string.IsNullOrEmpty(log.LastError)) { throw new IOException(log.LastError); }
                    RefreshDetails(null, EventArgs.Empty);
                }
            });
        }

        private void ShowNetworkLogSteps(object sender, EventArgs e)
        {
            RunLogAction(delegate(DiagnosticLog log)
            {
                Clipboard.SetText("edge://net-export");
                _service.RecordDiagnostics("NetworkLogInstructions");
                MessageBox.Show(this,
                    "已复制 edge://net-export，请粘贴到 Edge 地址栏。\r\n\r\n" +
                    "1. 选择 Start Logging to Disk，使用默认采集选项。\r\n" +
                    "2. 将 .json 保存到下方日志目录。\r\n" +
                    "3. 在另一个标签页重现登录失败，再回到采集页选择 Stop Logging。\r\n" +
                    "4. 排查时提供该 .json 和兼容桥的 .jsonl 日志。\r\n\r\n" + log.DirectoryPath,
                    "采集网页网络日志", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
        }

        private void RunLogAction(Action<DiagnosticLog> action)
        {
            try
            {
                if (_service.Diagnostics == null) { throw new InvalidOperationException("诊断日志未初始化。"); }
                action(_service.Diagnostics);
            }
            catch (Exception error)
            {
                _service.RecordError("DiagnosticLog", error);
                MessageBox.Show(this, error.Message, "日志操作失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void Undo(object sender, EventArgs e)
        {
            if (MessageBox.Show(
                    "撤销上次变更？",
                    "撤销上次变更",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }
            RunOperation(delegate { return _service.UndoLastChange(); });
        }

        private void RestoreBaseline(object sender, EventArgs e)
        {
            if (MessageBox.Show(
                    "恢复 CompatBridge 接管前的站点列表和策略？",
                    "恢复初始状态",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                return;
            }
            RunOperation(delegate { return _service.RestoreBaseline(); });
        }

        private void RecoverInterrupted(object sender, EventArgs e)
        {
            if (MessageBox.Show(
                    this,
                    "恢复到上次操作中断前的站点和策略？",
                    "恢复中断操作",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            {
                RunOperation(_service.RecoverInterruptedTransaction);
            }
        }

        private void RunOperation(Func<OperationResult> operation)
        {
            try
            {
                OperationResult result = operation();
                RefreshDetails(null, EventArgs.Empty);
                MessageBox.Show(
                    (result.Message ?? "已完成。") +
                        (result.RequiresEdgeRestart ? " 请重启 Edge 并检查应用结果。" : string.Empty),
                    "CompatBridge",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception error)
            {
                _service.RecordError("DiagnosticsOperation", error);
                MessageBox.Show(
                    error.Message,
                    "操作失败",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

    }
}
