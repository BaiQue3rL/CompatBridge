using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace CompatBridge
{
    internal static class EdgeRestartService
    {
        public static bool IsRunning()
        {
            Process[] processes = GetCurrentSessionProcesses();
            try
            {
                return processes.Length > 0;
            }
            finally
            {
                DisposeProcesses(processes);
            }
        }

        public static async Task<bool> RestartAsync(string edgePath)
        {
            Stopwatch timeout = Stopwatch.StartNew();
            HashSet<IntPtr> closeRequested = new HashSet<IntPtr>();
            while (true)
            {
                Process[] processes = GetCurrentSessionProcesses();
                try
                {
                    if (processes.Length == 0)
                    {
                        break;
                    }
                    if (timeout.Elapsed >= TimeSpan.FromSeconds(20))
                    {
                        return false;
                    }
                    foreach (Process process in processes)
                    {
                        try
                        {
                            IntPtr window = process.MainWindowHandle;
                            if (window != IntPtr.Zero &&
                                !closeRequested.Contains(window) &&
                                process.CloseMainWindow())
                            {
                                closeRequested.Add(window);
                            }
                        }
                        catch (InvalidOperationException)
                        {
                            // A browser process can exit between enumeration
                            // and the close request.
                        }
                    }
                }
                finally
                {
                    DisposeProcesses(processes);
                }
                await Task.Delay(250);
            }

            using (Process process = Process.Start(new ProcessStartInfo
            {
                FileName = edgePath,
                UseShellExecute = false
            }))
            {
                return process != null;
            }
        }

        private static Process[] GetCurrentSessionProcesses()
        {
            int sessionId;
            using (Process current = Process.GetCurrentProcess())
            {
                sessionId = current.SessionId;
            }
            Process[] processes = Process.GetProcessesByName("msedge");
            List<Process> selected = new List<Process>();
            try
            {
                foreach (Process process in processes)
                {
                    try
                    {
                        if (!process.HasExited && process.SessionId == sessionId)
                        {
                            selected.Add(process);
                            continue;
                        }
                    }
                    catch (InvalidOperationException)
                    {
                    }
                    process.Dispose();
                }
                return selected.ToArray();
            }
            catch
            {
                DisposeProcesses(processes);
                throw;
            }
        }

        private static void DisposeProcesses(IEnumerable<Process> processes)
        {
            foreach (Process process in processes)
            {
                process.Dispose();
            }
        }
    }
}
