using Microsoft.Win32;
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace CompatBridge.Core
{
    // Separate from the transaction journal: a failure here must never roll back
    // an otherwise successful policy transaction.
    internal sealed class DiagnosticLog
    {
        private readonly object _sync = new object();
        private readonly string _session = Guid.NewGuid().ToString("N");

        public static DiagnosticLog Current { get; set; }

        public static string DefaultDirectory
        {
            get
            {
                string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (string.IsNullOrEmpty(documents))
                {
                    documents = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Documents");
                }
                return Path.Combine(documents, "CompatBridge", "Logs");
            }
        }

        public DiagnosticLog(string directory)
        {
            DirectoryPath = Path.GetFullPath(directory);
            FilePath = Path.Combine(DirectoryPath,
                "CompatBridge-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) +
                "-" + _session.Substring(0, 8) + ".jsonl");
        }

        public string DirectoryPath { get; private set; }
        public string FilePath { get; private set; }
        public string LastError { get; private set; }

        public void ChangeDirectory(string directory)
        {
            lock (_sync)
            {
                string target = Path.GetFullPath(directory);
                Directory.CreateDirectory(target);
                string file = Path.Combine(target, Path.GetFileName(FilePath));
                // Verify writability before switching away from the current log.
                using (FileStream stream = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.Read)) { }
                Write("LogDirectory", "Changed", "NextDirectory=" + target);
                DirectoryPath = target;
                FilePath = file;
            }
        }

        public bool Write(string operation, string result, string details)
        {
            lock (_sync)
            {
                try
                {
                    Directory.CreateDirectory(DirectoryPath);
                    OperationLogRecord record = new OperationLogRecord
                    {
                        TimestampUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                        Operation = operation,
                        Result = result,
                        Details = Redact(details)
                    };
                    File.AppendAllText(FilePath, JsonFileStore.Serialize(record) + Environment.NewLine,
                        new UTF8Encoding(false));
                    LastError = null;
                    return true;
                }
                catch (Exception error)
                {
                    LastError = error.Message;
                    return false;
                }
            }
        }

        public void Error(string operation, Exception error)
        {
            Write(operation, "Error", error.ToString());
        }

        public void CaptureSnapshot(TransactionService service, string reason)
        {
            StringBuilder text = new StringBuilder();
            text.AppendLine("Reason=" + reason);
            text.AppendLine("ToolVersion=" + AppInfo.Version);
            text.AppendLine("TimeZone=" + TimeZoneInfo.Local.Id);
            text.AppendLine("DataRoot=" + service.Paths.Root);
            Capture(text, "Executable", delegate
            {
                string executable = Assembly.GetEntryAssembly().Location;
                return executable + "; SHA256=" + JsonFileStore.Sha256(executable);
            });
            Capture(text, "Environment", delegate
            {
                EnvironmentStatus status = service.GetEnvironmentStatus();
                return string.Format(CultureInfo.InvariantCulture,
                    "Windows={0}; Administrator={1}; Edge={2}; EdgePath={3}; SystemInstall={4}; " +
                    "Managed={5}; Version={6}; Published={7}; Phase={8}; Issues={9}; Conflicts={10}",
                    status.WindowsVersion, status.IsAdministrator, status.EdgeVersion, status.EdgePath,
                    status.EdgeSystemInstalled, status.IsManaged, status.ManagedVersion,
                    status.PublishedSiteListValue, status.StatePhase,
                    string.Join("; ", status.SupportIssues.ToArray()),
                    string.Join("; ", status.Conflicts.ToArray()));
            });
            RegistryPolicyService policies = service.Policies;
            string[] names = {
                RegistryPolicyService.IntegrationLevelName, RegistryPolicyService.SiteListName,
                RegistryPolicyService.CloudSiteListName, RegistryPolicyService.InitialListDelayName,
                RegistryPolicyService.SiteRedirectName, "InternetExplorerIntegrationComplexNavDataTypes"
            };
            foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            {
                foreach (string name in names)
                {
                    RegistryHive capturedHive = hive;
                    string capturedName = name;
                    Capture(text, hive + "." + name, delegate
                    {
                        return JsonFileStore.Serialize(policies.GetSnapshot(
                            capturedHive, RegistryPolicyService.EdgePolicySubKey, capturedName));
                    });
                }
            }
            Capture(text, "State", delegate
            {
                AppState state = service.GetState();
                return state == null ? "Absent" :
                    "Phase=" + state.Phase + "; Version=" + state.CurrentVersion +
                    "; XmlSHA256=" + state.XmlSha256 +
                    "; ManagesSiteRedirect=" + state.ManagesSiteRedirect +
                    "; PendingTransaction=" + state.PendingTransaction;
            });
            Capture(text, "SiteList", delegate
            {
                StringBuilder sites = new StringBuilder();
                foreach (ManagedSite site in service.GetSites())
                {
                    sites.AppendLine(site.Url + "; CompatMode=" + site.CompatMode +
                        "; OpenIn=" + (site.FollowCurrentMode ? "None" : "IE11") +
                        "; AllowRedirect=" + site.AllowRedirect);
                }
                if (File.Exists(service.Paths.Xml))
                {
                    sites.AppendLine("SHA256=" + JsonFileStore.Sha256(service.Paths.Xml));
                }
                return sites.ToString();
            });
            Write("Snapshot", "Info", text.ToString());
        }

        private static void Capture(StringBuilder text, string name, Func<string> read)
        {
            try { text.AppendLine(name + "=" + read()); }
            catch (Exception error) { text.AppendLine(name + ".Error=" + error); }
        }

        internal static string Redact(string text)
        {
            if (string.IsNullOrEmpty(text)) { return string.Empty; }
            // Inputs rejected during validation can still contain credentials or
            // tokens. Keep host/path for diagnosis; discard URL userinfo/query/fragment.
            string result = Regex.Replace(text, @"https?://[^\s<>""']+", delegate(Match match)
            {
                string url = match.Value;
                int authorityStart = url.IndexOf("://", StringComparison.Ordinal) + 3;
                int end = url.IndexOfAny(new[] { '/', '?', '#' }, authorityStart);
                if (end < 0) { end = url.Length; }
                int userInfo = url.LastIndexOf('@', end - 1, end - authorityStart);
                if (userInfo >= authorityStart) { url = url.Remove(authorityStart, userInfo - authorityStart + 1); }
                int query = url.IndexOfAny(new[] { '?', '#' });
                return query < 0 ? url : url.Substring(0, query) + "[redacted]";
            }, RegexOptions.IgnoreCase);
            result = Regex.Replace(result, @"[^\s/:<>""']+:[^\s/@<>""']*@(?=[a-z0-9])",
                "[redacted]@", RegexOptions.IgnoreCase);
            return Regex.Replace(result, @"[?#][^\s<>""']+", "[redacted]");
        }
    }
}
