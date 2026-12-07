using System;
using System.Threading;
using System.Windows.Forms;
using CompatBridge.Core;

namespace CompatBridge
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args != null &&
                Array.Exists(
                    args,
                    delegate(string value)
                    {
                        return string.Equals(
                            value,
                            "--smoke-test",
                            StringComparison.OrdinalIgnoreCase);
                    }))
            {
                RunSmokeTest();
                return;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, @"Global\CompatBridge-876b4d2b-76b9-4be2-98c7-1a2096becc78", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "兼容桥已在运行。",
                        "兼容桥",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                DiagnosticLog.Current = new DiagnosticLog(DiagnosticLog.DefaultDirectory);
                DiagnosticLog.Current.Write("Application", "Started", "Version=" + AppInfo.Version);
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    DiagnosticLog.Current.Write("UnhandledException", "Error", Convert.ToString(e.ExceptionObject));
                };
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    DiagnosticLog.Current.Error("ThreadException", e.Exception);
                    MessageBox.Show(e.Exception.Message, "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new MainForm());
                }
                catch (Exception error)
                {
                    DiagnosticLog.Current.Error("Application", error);
                    MessageBox.Show(error.Message, "启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    DiagnosticLog.Current.Write("Application", "Stopped", string.Empty);
                }
            }
        }

        private static void RunSmokeTest()
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (MainForm form = new MainForm())
                {
                    form.CreateControl();
                }
                using (BulkAddForm form = new BulkAddForm(
                    new CompatBridge.Core.TransactionService()))
                {
                    form.CreateControl();
                }
                using (DiagnosticsForm form = new DiagnosticsForm(
                    new CompatBridge.Core.TransactionService()))
                {
                    form.CreateControl();
                }
                Environment.ExitCode = 0;
            }
            catch
            {
                Environment.ExitCode = 1;
            }
        }
    }
}
