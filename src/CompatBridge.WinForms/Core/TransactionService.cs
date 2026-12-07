using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CompatBridge.Core
{
    internal sealed class TransactionService
    {
        private readonly RuntimePaths _paths;
        private readonly SiteListService _siteLists;
        private readonly RegistryPolicyService _policies;
        private readonly VersionSequenceService _versions;
        private readonly DiagnosticLog _diagnostics;

        public TransactionService()
            : this(AppInfo.DefaultDataRoot)
        {
        }

        public TransactionService(string dataRoot)
            : this(dataRoot, new RegistryPolicyService(), DiagnosticLog.Current)
        {
        }

        internal TransactionService(string dataRoot, RegistryPolicyService policies, DiagnosticLog diagnostics)
        {
            _paths = new RuntimePaths(dataRoot);
            _siteLists = new SiteListService();
            _policies = policies;
            _diagnostics = diagnostics;
            _versions = new VersionSequenceService(_paths, _siteLists);
        }

        public RuntimePaths Paths
        {
            get { return _paths; }
        }

        internal RegistryPolicyService Policies { get { return _policies; } }
        public DiagnosticLog Diagnostics { get { return _diagnostics; } }

        public void RecordDiagnostics(string reason)
        {
            if (_diagnostics == null) { return; }
            try { _diagnostics.CaptureSnapshot(this, reason); }
            catch (Exception error) { _diagnostics.Error("Snapshot", error); }
        }

        public void RecordError(string operation, Exception error)
        {
            if (_diagnostics != null) { _diagnostics.Error(operation, error); }
        }

        public EnvironmentStatus GetEnvironmentStatus()
        {
            return _policies.GetEnvironmentStatus(_paths);
        }

        public List<ManagedSite> GetSites()
        {
            if (!File.Exists(_paths.Xml))
            {
                return new List<ManagedSite>();
            }
            return _siteLists.Load(_paths.Xml).Sites;
        }

        public AppState GetState()
        {
            return LoadState();
        }

        public List<PreviewItem> PreviewAdd(
            IEnumerable<string> input,
            string compatMode,
            bool allowRedirect,
            bool followCurrentMode = false,
            bool matchWholeSite = false)
        {
            return InputNormalizer.PreviewAdd(
                input,
                GetSites(),
                compatMode,
                allowRedirect,
                followCurrentMode,
                matchWholeSite);
        }

        public List<PreviewItem> PreviewRemove(IEnumerable<string> input)
        {
            return InputNormalizer.PreviewRemove(input, GetSites());
        }

        public OperationResult AddSites(
            IEnumerable<string> input,
            string compatMode,
            bool allowRedirect,
            bool followCurrentMode = false,
            bool matchWholeSite = false)
        {
            using (FileStream operationLock = EnterOperationLock())
            {
                List<ManagedSite> existing = GetSites();
                List<PreviewItem> preview = InputNormalizer.PreviewAdd(
                    input,
                    existing,
                    compatMode,
                    allowRedirect,
                    followCurrentMode,
                    matchWholeSite);
                ThrowForInvalid(preview);
                List<PreviewItem> conflicts = preview.Where(
                    delegate(PreviewItem item)
                    {
                        return item.Classification ==
                            PreviewClassification.ConflictSettings;
                    }).ToList();
                if (conflicts.Count > 0)
                {
                    throw new InvalidOperationException(
                        "兼容设置冲突，未添加：" +
                        string.Join(
                            "；",
                            conflicts.Select(
                                delegate(PreviewItem item) { return item.Error ?? item.Url; }).ToArray()));
                }

                List<ManagedSite> additions = preview.Where(
                    delegate(PreviewItem item)
                    {
                        return item.Classification == PreviewClassification.Ready;
                    }).Select(
                    delegate(PreviewItem item)
                    {
                        return new ManagedSite
                        {
                            Url = item.Url,
                            CompatMode = compatMode,
                            AllowRedirect = allowRedirect,
                            FollowCurrentMode = followCurrentMode
                        };
                    }).ToList();
                bool addingIeDomain = matchWholeSite && !followCurrentMode;
                if (additions.Count == 0)
                {
                    AppState existingState = LoadState();
                    if (existingState != null &&
                        preview.Any(
                            delegate(PreviewItem item)
                            {
                                return item.Classification ==
                                    PreviewClassification.AlreadyExists;
                            }))
                    {
                        return ExecuteMutation(
                            "Refresh",
                            existing,
                            _versions.ReserveNext(existingState),
                            addingIeDomain: addingIeDomain);
                    }
                    return new OperationResult
                    {
                        Changed = false,
                        Operation = "Add",
                        Message = "没有可添加的新站点。"
                    };
                }

                AppState state = LoadState();
                int nextVersion = _versions.ReserveNext(state);
                if (matchWholeSite)
                {
                    HashSet<string> replaced = new HashSet<string>(
                        additions.Select(delegate(ManagedSite site) { return site.Url; }),
                        StringComparer.OrdinalIgnoreCase);
                    existing = existing.Where(delegate(ManagedSite site)
                    {
                        return !replaced.Contains(InputNormalizer.NormalizeForAdd(site.Url, true).Url);
                    }).ToList();
                }
                List<ManagedSite> combined = new List<ManagedSite>(existing);
                combined.AddRange(additions);
                return ExecuteMutation("Add", combined, nextVersion, addingIeDomain: addingIeDomain);
            }
        }

        public OperationResult RemoveSites(IEnumerable<string> input)
        {
            using (FileStream operationLock = EnterOperationLock())
            {
                List<ManagedSite> existing = GetSites();
                List<PreviewItem> preview =
                    InputNormalizer.PreviewRemove(input, existing);
                ThrowForInvalid(preview);
                HashSet<string> requested = new HashSet<string>(
                    preview.Where(
                        delegate(PreviewItem item)
                        {
                            return item.Classification ==
                                PreviewClassification.Matched;
                        }).Select(
                        delegate(PreviewItem item) { return item.Url; }),
                    StringComparer.OrdinalIgnoreCase);
                List<string> notFound = preview.Where(
                    delegate(PreviewItem item)
                    {
                        return item.Classification ==
                            PreviewClassification.NotFound;
                    }).Select(
                    delegate(PreviewItem item) { return item.Url; }).ToList();

                List<ManagedSite> matched = existing.Where(
                    delegate(ManagedSite site)
                    {
                        return requested.Contains(site.Url);
                    }).ToList();
                if (matched.Count == 0)
                {
                    return new OperationResult
                    {
                        Changed = false,
                        Operation = "Remove",
                        Matched = new List<string>(),
                        NotFound = notFound,
                        Message = "未找到要删除的网址。"
                    };
                }

                AppState state = LoadState();
                if (state == null)
                {
                    throw new InvalidOperationException(
                        "缺少 CompatBridge 状态文件，无法确认站点列表归属。");
                }
                int nextVersion = _versions.ReserveNext(state);
                List<ManagedSite> remaining = existing.Where(
                    delegate(ManagedSite site)
                    {
                        return !requested.Contains(site.Url);
                    }).ToList();
                OperationResult result = remaining.Count == 0
                    ? ExecuteDeactivation(state, nextVersion, "Remove")
                    : ExecuteMutation("Remove", remaining, nextVersion,
                        manageSiteRedirect: state.ManagesSiteRedirect &&
                            remaining.Any(delegate(ManagedSite site) { return !site.FollowCurrentMode; }));
                result.Matched = matched.Select(
                    delegate(ManagedSite site) { return site.Url; }).ToList();
                result.NotFound = notFound;
                return result;
            }
        }

        private OperationResult ExecuteDeactivation(
            AppState state,
            int version,
            string operation)
        {
            _policies.AssertMutationPreflight(_paths, state, _siteLists);
            string manifestPath = CreateBackup(operation, state.ManagesInitialListDelay, state.ManagesSiteRedirect);
            string baselinePath =
                AssertBackupPath(state.BaselineManifest);
            string publishedPath = _paths.GetPublishedXml(version);
            try
            {
                BeginApplying(state, manifestPath, null);

                _siteLists.SaveAtomic(
                    _paths.Xml,
                    version,
                    new ManagedSite[0]);
                JsonFileStore.CopyAtomic(_paths.Xml, publishedPath);

                RestoreBackup(baselinePath, releaseInitialListDelay: state.ManagesInitialListDelay,
                    restoreSiteRedirect: state.ManagesSiteRedirect);
                AppendLog(
                    operation,
                    "Success",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Version={0}; SiteCount=0; Deactivated=True; Backup={1}",
                        version,
                        manifestPath));
            }
            catch (Exception operationError)
            {
                try
                {
                    RestoreBackup(manifestPath);
                    AppendLog(
                        operation,
                        "RolledBack",
                        "Error=" + operationError.Message +
                        "; Backup=" + manifestPath);
                }
                catch (Exception rollbackError)
                {
                    throw new InvalidOperationException(
                        string.Format(
                            CultureInfo.CurrentCulture,
                            "删除最后一个网址失败，且自动回滚也失败。原始错误：{0}；回滚错误：{1}；备份：{2}",
                            operationError.Message,
                            rollbackError.Message,
                            manifestPath),
                        rollbackError);
                }
                throw new InvalidOperationException(
                    "删除失败，已自动回滚：" + operationError.Message,
                    operationError);
            }

            return new OperationResult
            {
                Changed = true,
                Operation = operation,
                Version = version,
                SiteCount = 0,
                BackupManifest = manifestPath,
                RequiresEdgeRestart = true,
                Message = "已删除最后一个网址，并恢复接管前的站点列表和策略。"
            };
        }

        public OperationResult UndoLastChange()
        {
            using (FileStream operationLock = EnterOperationLock())
            {
                AppState state = LoadState();
                if (state == null ||
                    string.IsNullOrWhiteSpace(state.LastTransaction))
                {
                    throw new InvalidOperationException(
                        "没有可撤销的 CompatBridge 变更。");
                }
                _policies.AssertMutationPreflight(_paths, state, _siteLists);
                string target = AssertBackupPath(state.LastTransaction);
                BackupManifest manifest =
                    JsonFileStore.Read<BackupManifest>(target);
                ValidateManifest(manifest);
                List<ManagedSite> restoredSites = new List<ManagedSite>();
                if (manifest.XmlExists)
                {
                    string backupXml = Path.Combine(
                        Path.GetDirectoryName(target),
                        "sites.xml");
                    restoredSites = _siteLists.Load(backupXml).Sites;
                }

                int version = _versions.ReserveNext(state);
                bool targetSiteRedirect = manifest.StateExists &&
                    JsonFileStore.Read<AppState>(Path.Combine(
                        Path.GetDirectoryName(target), "state.json")).ManagesSiteRedirect;
                OperationResult result = restoredSites.Count == 0
                    ? ExecuteDeactivation(state, version, "Undo")
                    : ExecuteMutation("Undo", restoredSites, version,
                        manageSiteRedirect: targetSiteRedirect);
                result.Message = "已撤销上次变更。";
                return result;
            }
        }

        public OperationResult RestoreBaseline()
        {
            using (FileStream operationLock = EnterOperationLock())
            {
                AppState state = LoadState();
                if (state == null ||
                    string.IsNullOrWhiteSpace(state.BaselineManifest))
                {
                    throw new InvalidOperationException(
                        "没有可恢复的 CompatBridge 初始状态。");
                }
                _policies.AssertMutationPreflight(_paths, state, _siteLists);
                string target = AssertBackupPath(state.BaselineManifest);
                string safety = CreateBackup("RestoreBaselineSafety", state.ManagesInitialListDelay,
                    state.ManagesSiteRedirect);
                try
                {
                    BeginApplying(state, safety, null);
                    RestoreBackup(target, releaseInitialListDelay: state.ManagesInitialListDelay,
                        restoreSiteRedirect: state.ManagesSiteRedirect);
                }
                catch (Exception restoreError)
                {
                    try
                    {
                        RestoreBackup(safety);
                    }
                    catch (Exception safetyError)
                    {
                        throw new InvalidOperationException(
                            string.Format(
                                CultureInfo.CurrentCulture,
                                "恢复初始状态失败，且无法恢复操作前状态。恢复错误：{0}；二次恢复错误：{1}；安全备份：{2}",
                                restoreError.Message,
                                safetyError.Message,
                                safety),
                            safetyError);
                    }
                    throw new InvalidOperationException(
                        "恢复初始状态失败，已恢复到操作前状态：" +
                        restoreError.Message,
                        restoreError);
                }

                AppendLog(
                    "RestoreBaseline",
                    "Success",
                    "Restored=" + target + "; Safety=" + safety);
                return new OperationResult
                {
                    Changed = true,
                    Operation = "RestoreBaseline",
                    BackupManifest = target,
                    RequiresEdgeRestart = true
                };
            }
        }

        public OperationResult RecoverInterruptedTransaction()
        {
            using (FileStream operationLock = EnterOperationLock())
            {
                AppState state = LoadState();
                if (state == null ||
                    !string.Equals(state.Phase, "Applying", StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(state.PendingTransaction))
                {
                    throw new InvalidOperationException(
                        "没有可自动恢复的中断事务。");
                }
                if (state.SchemaVersion != 1 ||
                    !string.Equals(
                        state.DataRoot,
                        _paths.Root,
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "中断事务的状态文件版本或数据目录不匹配。");
                }
                string expectedPolicy =
                    string.IsNullOrWhiteSpace(state.PendingSiteListValue)
                        ? state.ManagedSiteListValue
                        : state.PendingSiteListValue;
                if (!_policies.IsManagedSiteListPolicyValue(
                    _paths,
                    expectedPolicy))
                {
                    throw new InvalidOperationException(
                        "中断事务记录的站点列表路径与当前目录不一致。");
                }

                string pending = AssertBackupPath(state.PendingTransaction);
                BackupManifest manifest =
                    JsonFileStore.Read<BackupManifest>(pending);
                ValidateManifest(manifest);

                RegistryValueSnapshot currentLevel = _policies.GetSnapshot(
                    RegistryHive.LocalMachine,
                    RegistryPolicyService.EdgePolicySubKey,
                    RegistryPolicyService.IntegrationLevelName);
                RegistryValueSnapshot currentList = _policies.GetSnapshot(
                    RegistryHive.LocalMachine,
                    RegistryPolicyService.EdgePolicySubKey,
                    RegistryPolicyService.SiteListName);
                RegistryValueSnapshot intendedLevel = new RegistryValueSnapshot
                {
                    Exists = true,
                    Kind = (int)RegistryValueKind.DWord,
                    DwordValue = 1
                };
                RegistryValueSnapshot intendedList = new RegistryValueSnapshot
                {
                    Exists = true,
                    Kind = (int)RegistryValueKind.String,
                    StringValue = expectedPolicy
                };
                RegistryValueSnapshot intendedRedirect = state.ManagesSiteRedirect
                    ? RegistryPolicyService.KeepInPageNavigations : new RegistryValueSnapshot();
                if (string.IsNullOrEmpty(state.PendingSiteListValue) &&
                    (manifest.Operation == "Remove" ||
                        manifest.Operation == "Undo" ||
                        manifest.Operation == "RestoreBaselineSafety"))
                {
                    BackupManifest baseline = JsonFileStore.Read<BackupManifest>(
                        AssertBackupPath(state.BaselineManifest));
                    ValidateManifest(baseline);
                    intendedLevel = baseline.Registry.InternetExplorerIntegrationLevel;
                    intendedList = baseline.Registry.InternetExplorerIntegrationSiteList;
                    intendedRedirect = baseline.Registry.SiteRedirect ?? new RegistryValueSnapshot();
                }
                bool levelExpected =
                    RegistryPolicyService.SnapshotEquals(
                        currentLevel,
                        manifest.Registry.InternetExplorerIntegrationLevel) ||
                    RegistryPolicyService.SnapshotEquals(
                        currentLevel,
                        intendedLevel);
                bool listExpected =
                    RegistryPolicyService.SnapshotEquals(
                        currentList,
                        manifest.Registry.InternetExplorerIntegrationSiteList) ||
                    RegistryPolicyService.SnapshotEquals(
                        currentList,
                        intendedList);
                if (!levelExpected || !listExpected)
                {
                    throw new InvalidOperationException(
                        "中断后策略被外部修改，无法自动恢复。");
                }

                if (manifest.Registry.SiteRedirect != null || state.ManagesSiteRedirect)
                {
                    RegistryValueSnapshot currentRedirect = _policies.GetSiteRedirect();
                    if ((!RegistryPolicyService.SnapshotEquals(currentRedirect,
                            manifest.Registry.SiteRedirect ?? new RegistryValueSnapshot()) &&
                            !RegistryPolicyService.SnapshotEquals(currentRedirect, intendedRedirect)) ||
                        _policies.GetSnapshot(RegistryHive.CurrentUser,
                            RegistryPolicyService.EdgePolicySubKey, RegistryPolicyService.SiteRedirectName).Exists)
                    {
                        throw new InvalidOperationException("中断后登录跳转策略被外部修改，未覆盖。");
                    }
                }

                string safety = CreateBackup(
                    "InterruptedRecoverySafety", manifest.Registry.InitialListDelay != null,
                    manifest.Registry.SiteRedirect != null || state.ManagesSiteRedirect);
                try
                {
                    RestoreBackup(pending);
                    AppState restored = LoadState();
                    if (restored != null && restored.Phase == "Active")
                    {
                        OperationResult republished = ExecuteMutation(
                            "RecoverInterrupted",
                            GetSites(),
                            _versions.ReserveNext(restored),
                            recovery: true);
                        republished.Message = "已恢复中断前的规则并发布列表 v" +
                            republished.Version + "。";
                        return republished;
                    }
                }
                catch (Exception restoreError)
                {
                    try
                    {
                        RestoreBackup(safety);
                    }
                    catch (Exception safetyError)
                    {
                        throw new InvalidOperationException(
                            string.Format(
                                CultureInfo.CurrentCulture,
                                "中断恢复失败，且无法恢复操作前状态。恢复错误：{0}；二次恢复错误：{1}；安全备份：{2}",
                                restoreError.Message,
                                safetyError.Message,
                                safety),
                            safetyError);
                    }
                    throw new InvalidOperationException(
                        "中断恢复失败，已恢复到操作前状态：" +
                        restoreError.Message,
                        restoreError);
                }

                AppendLog(
                    "RecoverInterrupted",
                    "Success",
                    "Restored=" + pending + "; Safety=" + safety);
                return new OperationResult
                {
                    Changed = true,
                    Operation = "RecoverInterrupted",
                    BackupManifest = pending,
                    RequiresEdgeRestart = true
                };
            }
        }

        private OperationResult ExecuteMutation(
            string operation,
            List<ManagedSite> sites,
            int version,
            bool recovery = false,
            bool? manageSiteRedirect = null,
            bool addingIeDomain = false)
        {
            AppState state = LoadState();
            EnvironmentStatus environment =
                _policies.AssertMutationPreflight(_paths, state, _siteLists);
            bool acquireInitialListDelay =
                !recovery && sites.Count > 0 && (state == null || !state.ManagesInitialListDelay) &&
                _policies.CanEnableInitialListDelay(environment.EdgeVersion);
            bool hadSiteRedirect = state != null && state.ManagesSiteRedirect;
            bool acquireSiteRedirect = !hadSiteRedirect && (addingIeDomain || manageSiteRedirect == true) &&
                _policies.CanEnableSiteRedirect(environment.EdgeVersion);
            bool wantsSiteRedirect = manageSiteRedirect ?? (hadSiteRedirect || acquireSiteRedirect);
            if (wantsSiteRedirect && !hadSiteRedirect && !acquireSiteRedirect)
            {
                throw new InvalidOperationException("无法恢复原登录跳转设置。请核对 Edge 版本和已有的跳转策略。");
            }
            string manifestPath = CreateBackup(operation, acquireInitialListDelay,
                acquireSiteRedirect || hadSiteRedirect);
            string publishedPath = _paths.GetPublishedXml(version);
            string publishedPolicy =
                RegistryPolicyService.GetSiteListPolicyValue(publishedPath);
            if (state == null)
            {
                state = new AppState
                {
                    SchemaVersion = 1,
                    ToolVersion = AppInfo.Version,
                    InstallId = Guid.NewGuid().ToString(),
                    Phase = "Preparing",
                    DataRoot = _paths.Root,
                    ManagedSiteListValue = publishedPolicy,
                    CurrentVersion = 0,
                    XmlSha256 = null,
                    BaselineManifest = manifestPath,
                    LastTransaction = null,
                    PendingTransaction = manifestPath,
                    UpdatedAtUtc = UtcNow()
                };
            }

            bool initialListDelayWritten = false;
            bool siteRedirectWriteAttempted = false;
            try
            {
                state.ManagesInitialListDelay |= acquireInitialListDelay;
                state.ManagesSiteRedirect = wantsSiteRedirect;
                BeginApplying(state, manifestPath, publishedPolicy);

                _siteLists.SaveAtomic(_paths.Xml, version, sites);
                JsonFileStore.CopyAtomic(_paths.Xml, publishedPath);
                _policies.SetManagedPolicies(publishedPolicy);
                if (acquireInitialListDelay)
                {
                    _policies.EnableInitialListDelay(environment.EdgeVersion);
                    initialListDelayWritten = true;
                }
                if (wantsSiteRedirect != hadSiteRedirect)
                {
                    if (wantsSiteRedirect)
                    {
                        if (!_policies.CanEnableSiteRedirect(environment.EdgeVersion))
                        {
                            throw new InvalidOperationException("登录跳转策略已由其他来源配置。");
                        }
                    }
                    else
                    {
                        _policies.VerifySiteRedirect();
                    }
                    siteRedirectWriteAttempted = true;
                    _policies.Restore(RegistryPolicyService.SiteRedirectName, wantsSiteRedirect
                        ? RegistryPolicyService.KeepInPageNavigations : new RegistryValueSnapshot());
                }
                _policies.VerifyManagedPolicies(publishedPolicy);
                if (state.ManagesInitialListDelay)
                {
                    _policies.VerifyInitialListDelay();
                }
                if (state.ManagesSiteRedirect)
                {
                    _policies.VerifySiteRedirect();
                }

                state.Phase = "Active";
                state.ToolVersion = AppInfo.Version;
                state.ManagedSiteListValue = publishedPolicy;
                state.CurrentVersion = version;
                state.XmlSha256 = JsonFileStore.Sha256(_paths.Xml);
                if (!recovery)
                {
                    state.LastTransaction = manifestPath;
                }
                state.PendingTransaction = null;
                state.PendingSiteListValue = null;
                state.UpdatedAtUtc = UtcNow();
                JsonFileStore.WriteAtomic(_paths.State, state);
                AppendLog(
                    operation,
                    "Success",
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Version={0}; SiteCount={1}; Backup={2}",
                        version,
                        sites.Count,
                        manifestPath));
            }
            catch (Exception operationError)
            {
                try
                {
                    RestoreBackup(manifestPath, restoreInitialListDelay: initialListDelayWritten,
                        restoreSiteRedirect: siteRedirectWriteAttempted);
                    AppendLog(
                        operation,
                        "RolledBack",
                        "Error=" + operationError.Message +
                        "; Backup=" + manifestPath);
                }
                catch (Exception rollbackError)
                {
                    throw new InvalidOperationException(
                        string.Format(
                            CultureInfo.CurrentCulture,
                            "操作失败，且自动回滚也失败。原始错误：{0}；回滚错误：{1}；备份：{2}",
                            operationError.Message,
                            rollbackError.Message,
                            manifestPath),
                        rollbackError);
                }
                throw new InvalidOperationException(
                    "操作失败，已自动回滚：" + operationError.Message,
                    operationError);
            }

            return new OperationResult
            {
                Changed = true,
                Operation = operation,
                Version = version,
                SiteCount = sites.Count,
                BackupManifest = manifestPath,
                RequiresEdgeRestart = true
            };
        }

        private void BeginApplying(AppState state, string manifestPath, string publishedPolicy)
        {
            state.PendingTransaction = manifestPath;
            state.PendingSiteListValue = publishedPolicy;
            state.Phase = "Applying";
            state.UpdatedAtUtc = UtcNow();
            JsonFileStore.WriteAtomic(_paths.State, state);
        }

        private FileStream EnterOperationLock()
        {
            EnsureDirectories();
            try
            {
                return File.Open(
                    _paths.Lock,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None);
            }
            catch (IOException error)
            {
                throw new InvalidOperationException(
                    "另一个 CompatBridge 操作正在进行，请稍后重试。",
                    error);
            }
        }

        private void EnsureDirectories()
        {
            Directory.CreateDirectory(_paths.Root);
            Directory.CreateDirectory(_paths.Backups);
            Directory.CreateDirectory(_paths.Logs);
            Directory.CreateDirectory(_paths.Published);
        }

        private AppState LoadState()
        {
            if (!File.Exists(_paths.State))
            {
                return null;
            }
            try
            {
                return JsonFileStore.Read<AppState>(_paths.State);
            }
            catch (Exception error)
            {
                throw new InvalidDataException(
                    "无法读取状态文件 " + _paths.State + "：" + error.Message,
                    error);
            }
        }

        private string CreateBackup(string operation, bool backupInitialListDelay = false,
            bool backupSiteRedirect = false)
        {
            EnsureDirectories();
            RegistryValueSnapshot level = _policies.GetSnapshot(
                RegistryHive.LocalMachine,
                RegistryPolicyService.EdgePolicySubKey,
                RegistryPolicyService.IntegrationLevelName);
            RegistryValueSnapshot list = _policies.GetSnapshot(
                RegistryHive.LocalMachine,
                RegistryPolicyService.EdgePolicySubKey,
                RegistryPolicyService.SiteListName);

            string id =
                DateTime.UtcNow.ToString(
                    "yyyyMMddTHHmmssfffffffZ",
                    CultureInfo.InvariantCulture) +
                "-" +
                Guid.NewGuid().ToString("N");
            string directory = Path.Combine(_paths.Backups, id);
            Directory.CreateDirectory(directory);
            bool xmlExists = File.Exists(_paths.Xml);
            bool stateExists = File.Exists(_paths.State);
            if (xmlExists)
            {
                File.Copy(
                    _paths.Xml,
                    Path.Combine(directory, "sites.xml"),
                    true);
            }
            if (stateExists)
            {
                File.Copy(
                    _paths.State,
                    Path.Combine(directory, "state.json"),
                    true);
            }

            BackupManifest manifest = new BackupManifest
            {
                SchemaVersion = 1,
                Id = id,
                CreatedAtUtc = UtcNow(),
                Operation = operation,
                XmlExists = xmlExists,
                StateExists = stateExists,
                Registry = new RegistryBackup
                {
                    InternetExplorerIntegrationLevel = level,
                    InternetExplorerIntegrationSiteList = list,
                    InitialListDelay = backupInitialListDelay ? _policies.GetInitialListDelay() : null,
                    SiteRedirect = backupSiteRedirect ? _policies.GetSiteRedirect() : null
                }
            };
            string manifestPath = Path.Combine(directory, "manifest.json");
            JsonFileStore.WriteAtomic(manifestPath, manifest);
            return manifestPath;
        }

        private string AssertBackupPath(string manifestPath)
        {
            string fullManifest = Path.GetFullPath(manifestPath);
            string fullRoot = Path.GetFullPath(_paths.Backups)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            if (!fullManifest.StartsWith(
                fullRoot,
                StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    "状态文件引用了数据目录之外的备份，已拒绝恢复。");
            }
            if (!File.Exists(fullManifest))
            {
                throw new FileNotFoundException(
                    "找不到备份清单。",
                    fullManifest);
            }
            return fullManifest;
        }

        private void RestoreBackup(
            string manifestPath,
            bool releaseInitialListDelay = false,
            bool restoreInitialListDelay = true,
            bool? restoreSiteRedirect = null)
        {
            string safePath = AssertBackupPath(manifestPath);
            BackupManifest manifest =
                JsonFileStore.Read<BackupManifest>(safePath);
            ValidateManifest(manifest);
            string directory = Path.GetDirectoryName(safePath);

            if (manifest.XmlExists)
            {
                string xmlBackup = Path.Combine(directory, "sites.xml");
                if (!File.Exists(xmlBackup))
                {
                    throw new InvalidDataException(
                        "备份清单声明存在 XML，但备份文件缺失。");
                }
                _siteLists.Load(xmlBackup);
                JsonFileStore.CopyAtomic(xmlBackup, _paths.Xml);
            }
            else if (File.Exists(_paths.Xml))
            {
                File.Delete(_paths.Xml);
            }

            RegistryValueSnapshot initialListDelay = manifest.Registry.InitialListDelay;
            if (restoreInitialListDelay && (initialListDelay != null || releaseInitialListDelay))
            {
                _policies.RestoreInitialListDelay(initialListDelay ?? new RegistryValueSnapshot());
            }
            if (restoreSiteRedirect ?? (manifest.Registry.SiteRedirect != null))
            {
                _policies.RestoreSiteRedirect(manifest.Registry.SiteRedirect ?? new RegistryValueSnapshot());
            }
            _policies.Restore(
                RegistryPolicyService.IntegrationLevelName,
                manifest.Registry.InternetExplorerIntegrationLevel);
            _policies.Restore(
                RegistryPolicyService.SiteListName,
                manifest.Registry.InternetExplorerIntegrationSiteList);

            if (manifest.StateExists)
            {
                string stateBackup = Path.Combine(directory, "state.json");
                if (!File.Exists(stateBackup))
                {
                    throw new InvalidDataException(
                        "备份清单声明存在状态文件，但备份文件缺失。");
                }
                JsonFileStore.Read<AppState>(stateBackup);
                JsonFileStore.CopyAtomic(stateBackup, _paths.State);
            }
            else if (File.Exists(_paths.State))
            {
                File.Delete(_paths.State);
            }
        }

        private static void ValidateManifest(BackupManifest manifest)
        {
            if (manifest == null ||
                manifest.SchemaVersion != 1 ||
                manifest.Registry == null ||
                manifest.Registry.InternetExplorerIntegrationLevel == null ||
                manifest.Registry.InternetExplorerIntegrationSiteList == null)
            {
                throw new InvalidDataException(
                    "备份清单版本无效或缺少注册表快照。");
            }
        }

        private void AppendLog(
            string operation,
            string result,
            string details)
        {
            EnsureDirectories();
            OperationLogRecord record = new OperationLogRecord
            {
                TimestampUtc = UtcNow(),
                Operation = operation,
                Result = result,
                Details = details
            };
            File.AppendAllText(
                _paths.Log,
                JsonFileStore.Serialize(record) + Environment.NewLine,
                new UTF8Encoding(false));
            if (_diagnostics != null)
            {
                _diagnostics.Write(operation, result, details);
                RecordDiagnostics(operation + ":" + result);
            }
        }

        private static void ThrowForInvalid(List<PreviewItem> preview)
        {
            List<PreviewItem> invalid = preview.Where(
                delegate(PreviewItem item)
                {
                    return item.Classification == PreviewClassification.Invalid;
                }).ToList();
            if (invalid.Count == 0)
            {
                return;
            }
            throw new InvalidOperationException(
                "存在非法输入，未做任何修改：" +
                string.Join(
                    "；",
                    invalid.Select(
                        delegate(PreviewItem item)
                        {
                            return item.Raw + "（" + item.Error + "）";
                        }).ToArray()));
        }

        private static string UtcNow()
        {
            return DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
        }
    }
}
