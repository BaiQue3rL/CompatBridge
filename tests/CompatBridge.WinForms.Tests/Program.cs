using CompatBridge.Core;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CompatBridge.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static int Main(string[] args)
        {
            string root = args.Length > 0
                ? Path.GetFullPath(args[0])
                : Path.Combine(
                    Path.GetTempPath(),
                    "CompatBridge.Tests." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            Run("规范化裸域名", delegate
            {
                NormalizedSite site = InputNormalizer.Normalize("OA.Example.COM");
                True(site.IsValid, "条目应有效");
                Equal("oa.example.com", site.Url, "域名规范化");
            });
            Run("保留端口和路径", delegate
            {
                NormalizedSite site = InputNormalizer.Normalize(
                    "https://ERP.example.com:8443/legacy/login");
                Equal(
                    "erp.example.com:8443/legacy/login",
                    site.Url,
                    "URL 规范化");
                Equal(8443, site.Port.Value, "端口");
            });
            Run("移除查询和片段", delegate
            {
                NormalizedSite site = InputNormalizer.Normalize(
                    "https://example.com/app?q=1#top");
                Equal("example.com/app", site.Url, "查询片段移除");
                Equal(2, site.Warnings.Count, "警告数");
            });
            Run("保留路径开头的多重斜杠", delegate
            {
                NormalizedSite site = InputNormalizer.Normalize(
                    "https://example.com//legacy/app?tenant=west");
                Equal("example.com//legacy/app", site.Url, "保留原路径");
                Equal(site.Url, InputNormalizer.Normalize(site.Url).Url, "再次规范化");
            });
            Run("接受 IPv4", delegate
            {
                NormalizedSite site = InputNormalizer.Normalize(
                    "192.168.10.20:8080/oa");
                True(site.IsValid, "IPv4 应有效");
                Equal(
                    "192.168.10.20:8080/oa",
                    site.Url,
                    "IPv4 规范化");
            });
            Run("拒绝非法数字地址", delegate
            {
                True(
                    !InputNormalizer.Normalize("999.999.999.999").IsValid,
                    "非法 IPv4 必须拒绝");
            });
            Run("拒绝通配符和凭据", delegate
            {
                True(
                    !InputNormalizer.Normalize("*.example.com").IsValid,
                    "通配符必须拒绝");
                True(
                    !InputNormalizer.Normalize(
                        "https://user:pass@example.com").IsValid,
                    "凭据必须拒绝");
            });
            Run("识别重复和已有站点", delegate
            {
                List<PreviewItem> preview = InputNormalizer.PreviewAdd(
                    new[] { "a.example.com\na.example.com\tb.example.com" },
                    new[]
                    {
                        new ManagedSite
                        {
                            Url = "b.example.com",
                            CompatMode = "Default",
                            AllowRedirect = false
                        }
                    },
                    "Default",
                    false);
                Equal(3, preview.Count, "预览数");
                Equal(
                    PreviewClassification.Ready,
                    preview[0].Classification,
                    "第一项");
                Equal(
                    PreviewClassification.DuplicateInput,
                    preview[1].Classification,
                    "重复项");
                Equal(
                    PreviewClassification.AlreadyExists,
                    preview[2].Classification,
                    "已有项");
            });
            Run("识别兼容设置冲突", delegate
            {
                List<PreviewItem> preview = InputNormalizer.PreviewAdd(
                    new[] { "conflict.example.com" },
                    new[]
                    {
                        new ManagedSite
                        {
                            Url = "conflict.example.com",
                            CompatMode = "IE8Enterprise",
                            AllowRedirect = false
                        }
                    },
                    "Default",
                    false);
                Equal(
                    PreviewClassification.ConflictSettings,
                    preview[0].Classification,
                    "设置冲突");
            });
            Run("读取 TXT 单列并跳过表头", delegate
            {
                string path = Path.Combine(root, "sites.txt");
                File.WriteAllText(
                    path,
                    "网址\r\nOA.example.com\r\n192.168.1.10/oa\r\n");
                List<string> entries =
                    SiteInputFileReader.ReadEntries(path);
                Equal(2, entries.Count, "TXT 条目数");
                Equal("OA.example.com", entries[0], "TXT 第一项");
            });
            Run("读取 CSV 第一列和引号", delegate
            {
                string path = Path.Combine(root, "sites.csv");
                File.WriteAllText(
                    path,
                    "URL,备注\r\n\"oa.example.com/app,legacy\",\"旧系统\"\r\n" +
                    "erp.example.com,ERP\r\n");
                List<string> entries =
                    SiteInputFileReader.ReadEntries(path);
                Equal(2, entries.Count, "CSV 条目数");
                Equal(
                    "oa.example.com/app,legacy",
                    entries[0],
                    "CSV 引号字段");
                Equal("erp.example.com", entries[1], "CSV 第二项");
            });
            Run("生成并读取 Site List v2", delegate
            {
                SiteListService service = new SiteListService();
                string path = Path.Combine(root, "sites.xml");
                service.SaveAtomic(
                    path,
                    7,
                    new[]
                    {
                        new ManagedSite
                        {
                            Url = "oa.example.com",
                            CompatMode = "Default",
                            AllowRedirect = false
                        },
                        new ManagedSite
                        {
                            Url = "erp.example.com:8443/legacy",
                            CompatMode = "IE8Enterprise",
                            AllowRedirect = true
                        }
                    });
                SiteListDocument loaded = service.Load(path);
                Equal(7, loaded.Version, "XML 版本");
                Equal(2, loaded.Sites.Count, "站点数");
                Equal(
                    "IE8Enterprise",
                    loaded.Sites[1].CompatMode,
                    "兼容模式");
                True(loaded.Sites[1].AllowRedirect, "重定向属性");
            });
            Run("空列表 XML 有效", delegate
            {
                SiteListService service = new SiteListService();
                string path = Path.Combine(root, "empty-sites.xml");
                service.SaveAtomic(path, 8, new ManagedSite[0]);
                Equal(0, service.Load(path).Sites.Count, "空列表站点数");
            });
            Run("中立登录站点往返与设置冲突", delegate
            {
                SiteListService service = new SiteListService();
                string path = Path.Combine(root, "neutral-sites.xml");
                service.SaveAtomic(path, 9, new[]
                {
                    new ManagedSite
                    {
                        Url = "sso.example.com/login",
                        CompatMode = "Default",
                        FollowCurrentMode = true
                    }
                });
                List<ManagedSite> sites = service.Load(path).Sites;
                True(sites.Single().FollowCurrentMode, "保持当前模式");
                Equal(PreviewClassification.ConflictSettings, InputNormalizer.PreviewAdd(
                    new[] { "sso.example.com/login" }, sites, "Default", false).Single().Classification,
                    "避免覆盖中立规则");
            });
            Run("状态 JSON 往返", delegate
            {
                AppState state = new AppState
                {
                    SchemaVersion = 1,
                    ToolVersion = AppInfo.Version,
                    InstallId = Guid.NewGuid().ToString(),
                    Phase = "Active",
                    DataRoot = root,
                    ManagedSiteListValue = "file:///C:/ProgramData/CompatBridge/sites.xml",
                    CurrentVersion = 9,
                    XmlSha256 = "abc",
                    BaselineManifest = "baseline",
                    LastTransaction = "last",
                    PendingTransaction = null,
                    UpdatedAtUtc = DateTime.UtcNow.ToString("o")
                };
                string path = Path.Combine(root, "state.json");
                JsonFileStore.WriteAtomic(path, state);
                AppState loaded = JsonFileStore.Read<AppState>(path);
                Equal("Active", loaded.Phase, "状态阶段");
                Equal(9, loaded.CurrentVersion, "状态版本");
            });
            Run("本地策略使用 file URI", delegate
            {
                string value = RegistryPolicyService.GetSiteListPolicyValue(
                    Path.Combine(root, "sites.xml"));
                True(
                    value.StartsWith("file:///", StringComparison.OrdinalIgnoreCase),
                    "必须使用 file URI");
                True(
                    value.EndsWith("/sites.xml", StringComparison.OrdinalIgnoreCase),
                    "必须指向 sites.xml");
            });
            Run("仅接受 CompatBridge 自有发布目录", delegate
            {
                RuntimePaths paths = new RuntimePaths(
                    Path.Combine(root, "owned-policy"));
                RegistryPolicyService policies = new RegistryPolicyService();
                True(
                    policies.IsManagedSiteListPolicyValue(
                        paths,
                        RegistryPolicyService.GetSiteListPolicyValue(paths.Xml)),
                    "兼容旧版主列表路径");
                True(
                    policies.IsManagedSiteListPolicyValue(
                        paths,
                        RegistryPolicyService.GetSiteListPolicyValue(
                            paths.GetPublishedXml(12))),
                    "接受版本化发布路径");
                True(
                    !policies.IsManagedSiteListPolicyValue(
                        paths,
                        RegistryPolicyService.GetSiteListPolicyValue(
                            Path.Combine(root, "outside.xml"))),
                    "拒绝数据目录之外的路径");
            });
            Run("注册表快照比较", delegate
            {
                RegistryValueSnapshot left = new RegistryValueSnapshot
                {
                    Exists = true,
                    Kind = (int)RegistryValueKind.DWord,
                    DwordValue = 1
                };
                RegistryValueSnapshot right = new RegistryValueSnapshot
                {
                    Exists = true,
                    Kind = (int)RegistryValueKind.DWord,
                    DwordValue = 1
                };
                True(
                    RegistryPolicyService.SnapshotEquals(left, right),
                    "相同快照应相等");
            });
            Run("注册表值名忽略大小写", delegate
            {
                const string subKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
                RegistryPolicyService policies = new RegistryPolicyService();
                RegistryValueSnapshot exact = policies.GetSnapshot(
                    RegistryHive.LocalMachine, subKey, "ProductName");
                RegistryValueSnapshot otherCase = policies.GetSnapshot(
                    RegistryHive.LocalMachine, subKey, "productname");
                True(exact.Exists, "Windows ProductName 存在");
                True(RegistryPolicyService.SnapshotEquals(exact, otherCase), "读取同一个值");
            });
            Run("仅有本地记录时报告策略异常", delegate
            {
                RuntimePaths paths = new RuntimePaths(Path.Combine(root, "unapplied"));
                Directory.CreateDirectory(paths.Root);
                JsonFileStore.WriteAtomic(paths.State, new AppState
                {
                    SchemaVersion = 1,
                    Phase = "Active",
                    DataRoot = paths.Root,
                    CurrentVersion = 9,
                    ManagedSiteListValue = RegistryPolicyService.GetSiteListPolicyValue(
                        paths.GetPublishedXml(9))
                });
                EnvironmentStatus status = new RegistryPolicyService().GetEnvironmentStatus(paths);
                Equal(9, status.ManagedVersion, "保留记录版本");
                True(!status.IsManaged && status.HasBlockingConflict, "标出策略未发布");
            });
            Run("站点列表版本跨撤销和恢复保持递增", delegate
            {
                string versionRoot = Path.Combine(root, "version-sequence");
                RuntimePaths paths = new RuntimePaths(versionRoot);
                Directory.CreateDirectory(paths.Backups);
                Directory.CreateDirectory(paths.Logs);
                SiteListService siteLists = new SiteListService();
                siteLists.SaveAtomic(
                    paths.Xml,
                    4,
                    new ManagedSite[0]);
                string backupDirectory = Path.Combine(paths.Backups, "older");
                Directory.CreateDirectory(backupDirectory);
                siteLists.SaveAtomic(
                    Path.Combine(backupDirectory, "sites.xml"),
                    8,
                    new ManagedSite[0]);
                File.WriteAllText(
                    paths.Log,
                    "{\"Version\":11}\r\nVersion=10");

                VersionSequenceService versions =
                    new VersionSequenceService(paths, siteLists);
                AppState state = new AppState { CurrentVersion = 7 };
                Equal(11, versions.GetHighWater(state), "历史最高版本");
                Equal(12, versions.ReserveNext(state), "首次保留版本");

                state.CurrentVersion = 1;
                siteLists.SaveAtomic(paths.Xml, 1, new ManagedSite[0]);
                Equal(13, versions.ReserveNext(state), "恢复旧内容后的后续版本");
            });

            Run("整站输入提取域名并保留端口和原网址", delegate
            {
                const string input = "https://OA.Example.COM:8443/legacy/login?from=edge#sign-in";
                NormalizedSite site = InputNormalizer.NormalizeForAdd(input, true);
                True(site.IsValid, "完整网址有效");
                Equal("oa.example.com:8443", site.Url, "匹配整个主机和指定端口");
                Equal(string.Empty, site.Path, "不限制登录路径");
                Equal(input, site.Raw, "原网址保留用于访问");
                Equal("oa.example.com", InputNormalizer.NormalizeForAdd("http://oa.example.com/home", true).Url,
                    "没有显式端口时不添加端口");
                Equal("192.168.1.10:8080", InputNormalizer.NormalizeForAdd("192.168.1.10:8080/oa", true).Url,
                    "IP 同样按整站处理");
                Equal("oa.example.com:8443/legacy/login", InputNormalizer.NormalizeForAdd(input, false).Url,
                    "路径选项保留原来的精确范围");
                True(!InputNormalizer.NormalizeForAdd("ftp://oa.example.com/login", true).IsValid,
                    "整站模式不放宽输入校验");
            });
            Run("整站批量预览按域名去重并保护不同设置", delegate
            {
                List<PreviewItem> duplicate = InputNormalizer.PreviewAdd(new[] {
                    "https://oa.example.com/login", "http://oa.example.com/home" },
                    new ManagedSite[0], "Default", true, matchWholeSite: true);
                Equal(PreviewClassification.Ready, duplicate[0].Classification, "首个整站条目");
                Equal(PreviewClassification.DuplicateInput, duplicate[1].Classification, "不同路径属于同一整站");
                foreach (ManagedSite old in new[] {
                    new ManagedSite { Url = "oa.example.com/sso", CompatMode = "Default", FollowCurrentMode = true },
                    new ManagedSite { Url = "oa.example.com/app", CompatMode = "IE8Enterprise" } })
                {
                    PreviewItem conflict = InputNormalizer.PreviewAdd(new[] { "oa.example.com/login" },
                        new[] { old }, "Default", true, matchWholeSite: true).Single();
                    Equal(PreviewClassification.ConflictSettings, conflict.Classification, "不能覆盖已有不同模式");
                    True(conflict.Error.Contains(old.Url), "指出具体冲突规则");
                }
            });
            Run("整站添加合并旧路径、支持重定向并可撤销", delegate
            {
                MemoryPolicies policies = new MemoryPolicies();
                TransactionService service = new TransactionService(Path.Combine(root, "whole-site-upgrade"), policies, null);
                service.AddSites(new[] { "oa.example.com/login", "oa.example.com/home",
                    "oa.example.com:8080/other", "other.example.com/app", "not-oa.example.com/app" }, "Default", false);
                List<ManagedSite> before = service.GetSites();
                True(!policies.GetSiteRedirect().Exists, "显式路径规则不接管整站跳转策略");
                OperationResult whole = service.AddSites(new[] { "https://oa.example.com/login?from=edge" },
                    "Default", true, matchWholeSite: true);
                List<ManagedSite> after = service.GetSites();
                Equal(4, after.Count, "两个旧路径合为一个整站规则");
                ManagedSite site = after.Single(delegate(ManagedSite s) { return s.Url == "oa.example.com"; });
                True(site.AllowRedirect && !site.FollowCurrentMode, "从重定向进入同一域名也进入 IE 模式");
                True(after.Any(delegate(ManagedSite s) { return s.Url == "oa.example.com:8080/other"; }), "保留其他显式端口");
                True(after.Any(delegate(ManagedSite s) { return s.Url == "other.example.com/app"; }), "保留其他域名");
                True(after.Any(delegate(ManagedSite s) { return s.Url == "not-oa.example.com/app"; }), "不用字符串包含扩大范围");
                Equal(2, policies.GetSiteRedirect().DwordValue, "整站添加同时处理未配置的登录跳转");
                System.Xml.XmlDocument xml = new System.Xml.XmlDocument();
                xml.Load(service.Paths.Xml);
                Equal("true", ((System.Xml.XmlElement)xml.SelectSingleNode(
                    "/site-list/site[@url='oa.example.com']/open-in")).GetAttribute("allow-redirect"),
                    "实际发布的 XML 允许重定向");
                OperationResult undo = service.UndoLastChange();
                Equal(string.Join("|", before.Select(delegate(ManagedSite s) { return s.Url; }).ToArray()),
                    string.Join("|", service.GetSites().Select(delegate(ManagedSite s) { return s.Url; }).ToArray()),
                    "撤销恢复原路径规则");
                True(service.GetSites().All(delegate(ManagedSite s) { return !s.AllowRedirect; }), "撤销恢复原重定向设置");
                True(!policies.GetSiteRedirect().Exists && !service.GetState().ManagesSiteRedirect,
                    "同一次撤销恢复原跳转策略和归属");
                True(undo.Version > whole.Version, "撤销仍发布更高版本");
            });
            Run("已有整站升级重定向、重复添加及失败回滚", delegate
            {
                MemoryPolicies policies = new MemoryPolicies();
                TransactionService service = new TransactionService(Path.Combine(root, "whole-site-refresh"), policies, null);
                service.AddSites(new[] { "oa.example.com" }, "Default", false);
                OperationResult upgrade = service.AddSites(new[] { "oa.example.com/login" },
                    "Default", true, matchWholeSite: true);
                True(service.GetSites().Single().AllowRedirect, "旧整站规则升级重定向设置");
                OperationResult refresh = service.AddSites(new[] { "oa.example.com/home" },
                    "Default", true, matchWholeSite: true);
                Equal(1, service.GetSites().Count, "不产生重复整站规则");
                True(refresh.Version > upgrade.Version, "重新发布更高版本");

                MemoryPolicies rollbackPolicies = new MemoryPolicies();
                TransactionService rollback = new TransactionService(Path.Combine(root, "whole-site-rollback"), rollbackPolicies, null);
                rollback.AddSites(new[] { "oa.example.com/login" }, "Default", false);
                string oldXml = File.ReadAllText(rollback.Paths.Xml);
                AppState oldState = rollback.GetState();
                rollbackPolicies.FailNextSiteListWrite = true;
                Throws(delegate { return rollback.AddSites(new[] { "oa.example.com/login" },
                    "Default", true, matchWholeSite: true); }, "合并后策略写入失败");
                Equal(oldXml, File.ReadAllText(rollback.Paths.Xml), "失败后恢复原 XML");
                Equal(oldState.ManagedSiteListValue, rollback.GetState().ManagedSiteListValue, "失败后恢复发布地址");
            });

            Run("文档日志写入、脱敏和更改目录", delegate
            {
                string logRoot = Path.Combine(root, "diagnostic-log");
                DiagnosticLog log = new DiagnosticLog(logRoot);
                True(DiagnosticLog.DefaultDirectory.StartsWith(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    StringComparison.OrdinalIgnoreCase), "默认使用用户文档目录");
                True(log.Write("测试", "Error", "https://user:secret@oa.example.com/login?token=private#hash"),
                    "成功写入");
                OperationLogRecord record = JsonFileStore.Deserialize<OperationLogRecord>(
                    File.ReadAllLines(log.FilePath).Single());
                Equal("测试", record.Operation, "UTF-8 中文往返");
                True(record.Details.Contains("oa.example.com/login"), "保留主机和路径");
                True(!record.Details.Contains("secret") && !record.Details.Contains("private"), "剔除凭据和令牌");
                True(!DiagnosticLog.Redact("user:secret@oa.example.com/login?token=private").Contains("secret"),
                    "校验失败的无协议输入也脱敏");
                string firstFile = log.FilePath;
                log.ChangeDirectory(Path.Combine(root, "alternate-logs"));
                log.Write("Changed", "Info", "新目录");
                True(File.ReadAllText(log.FilePath).Contains("新目录"), "新位置记录日志");
                True(File.Exists(firstFile), "原始日志保留");
            });
            Run("日志故障不影响策略事务", delegate
            {
                string blocked = Path.Combine(root, "blocked-log-directory");
                File.WriteAllText(blocked, "a file is not a directory");
                DiagnosticLog log = new DiagnosticLog(blocked);
                True(!log.Write("Test", "Info", "unwritable"), "报告日志失败");
                True(!string.IsNullOrEmpty(log.LastError), "保留可见错误");
                MemoryPolicies policies = new MemoryPolicies();
                TransactionService service = new TransactionService(Path.Combine(root, "log-failure-runtime"), policies, log);
                True(service.AddSites(new[] { "oa.example.com" }, "Default", true, matchWholeSite: true).Changed, "添加成功");
                Equal(2, policies.GetSiteRedirect().DwordValue, "日志失败时仍设置登录跳转");
                Equal("Active", service.GetState().Phase, "没有因日志失败回滚");
            });
            Run("整站添加同时设置登录跳转，支持撤销和最后删除", delegate
            {
                MemoryPolicies policies = new MemoryPolicies();
                DiagnosticLog log = new DiagnosticLog(Path.Combine(root, "redirect-logs"));
                TransactionService service = new TransactionService(Path.Combine(root, "redirect-lifecycle"), policies, log);
                OperationResult add = service.AddSites(new[] { "oa.example.com/login" }, "Default", true, matchWholeSite: true);
                Equal(2, policies.GetSiteRedirect().DwordValue, "表单和跳转保留 IE 模式");
                True(service.GetState().ManagesSiteRedirect, "首次添加即记录策略归属");
                True(service.GetState().ManagedSiteListValue.EndsWith("sites-v" + add.Version + ".xml"), "新发布地址");
                Equal(1, Directory.GetDirectories(service.Paths.Backups).Length, "规则和策略共用一次事务");
                OperationResult undo = service.UndoLastChange();
                True(!policies.GetSiteRedirect().Exists && service.GetState() == null, "撤销首次添加释放跳转策略");
                True(undo.Version > add.Version, "撤销版本继续递增");
                service.AddSites(new[] { "oa.example.com/login", "erp.example.com/home" },
                    "Default", true, matchWholeSite: true);
                Equal(2, policies.GetSiteRedirect().DwordValue, "批量整站添加也设置登录跳转");
                int writes = policies.RedirectWrites;
                service.AddSites(new[] { "oa.example.com/home" }, "Default", true, matchWholeSite: true);
                service.RemoveSites(new[] { "erp.example.com" });
                Equal(writes, policies.RedirectWrites, "重复添加或删除部分域名无需重写跳转策略");
                Equal(2, policies.GetSiteRedirect().DwordValue, "其他整站仍使用跳转策略");
                service.RemoveSites(new[] { "oa.example.com" });
                True(!policies.GetSiteRedirect().Exists, "删除最后一项释放策略");
                True(!File.Exists(service.Paths.State), "恢复接管前的状态");
                string diagnosticText = File.ReadAllText(log.FilePath);
                True(diagnosticText.Contains("\"Operation\":\"Add\"") && diagnosticText.Contains("SiteList="), "日志包含操作和配置快照");
            });
            Run("已有登录跳转策略时添加域名沿用外部设置", delegate
            {
                foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                {
                    foreach (int value in new[] { 0, 1, 2 })
                    {
                        MemoryPolicies policies = new MemoryPolicies();
                        TransactionService service = new TransactionService(Path.Combine(root,
                            "external-redirect-" + hive + value), policies, null);
                        policies.Set(hive, RegistryPolicyService.SiteRedirectName, new RegistryValueSnapshot
                            { Exists = true, Kind = (int)RegistryValueKind.DWord, DwordValue = value });
                        True(service.AddSites(new[] { "oa.example.com/login" }, "Default", true, matchWholeSite: true).Changed,
                            "已有外部跳转设置时仍可添加整站");
                        True(!service.GetState().ManagesSiteRedirect, "值相同也不接管外部策略");
                        service.RemoveSites(new[] { "oa.example.com" });
                        RegistryValueSnapshot external = policies.GetSnapshot(hive,
                            RegistryPolicyService.EdgePolicySubKey, RegistryPolicyService.SiteRedirectName);
                        True(external.Exists && external.DwordValue == value, "删除最后一项后外部值仍在");
                        Equal(0, policies.RedirectWrites, "未写入任何跳转策略");
                    }
                }
            });
            Run("旧版整站重新添加时补齐登录跳转，旧 Edge 仍可用整站规则", delegate
            {
                MemoryPolicies policies = new MemoryPolicies { EdgeVersion = "80.0.0.0" };
                TransactionService service = new TransactionService(Path.Combine(root, "redirect-refresh"), policies, null);
                OperationResult first = service.AddSites(new[] { "oa.example.com/login" }, "Default", true, matchWholeSite: true);
                Equal("oa.example.com", service.GetSites().Single().Url, "旧 Edge 仍使用域名");
                True(!policies.GetSiteRedirect().Exists && !service.GetState().ManagesSiteRedirect, "Edge 80 跳过跳转策略");
                policies.EdgeVersion = "81.0.0.0";
                OperationResult refresh = service.AddSites(new[] { "oa.example.com/home" }, "Default", true, matchWholeSite: true);
                True(refresh.Operation == "Refresh" && refresh.Version > first.Version, "已有整站重新发布");
                Equal(2, policies.GetSiteRedirect().DwordValue, "已有整站也能取得跳转策略");
                service.UndoLastChange();
                True(!policies.GetSiteRedirect().Exists && !service.GetState().ManagesSiteRedirect, "撤销保留原整站及其归属");
                Equal("oa.example.com", service.GetSites().Single().Url, "原整站保留");
            });
            Run("仅剩中立站点时释放跳转策略，撤销可恢复", delegate
            {
                MemoryPolicies policies = new MemoryPolicies();
                TransactionService service = new TransactionService(Path.Combine(root, "redirect-neutral"), policies, null);
                string[] login = { "login.example.com" };
                string[] oa = { "oa.example.com" };
                service.AddSites(login, "Default", false, followCurrentMode: true, matchWholeSite: true);
                True(!policies.GetSiteRedirect().Exists, "单独添加中立站点不接管跳转策略");
                service.RemoveSites(login);

                service.AddSites(oa, "Default", true, matchWholeSite: true);
                service.AddSites(login, "Default", false, followCurrentMode: true, matchWholeSite: true);
                service.RemoveSites(oa);
                True(!policies.GetSiteRedirect().Exists && service.GetSites().Single().FollowCurrentMode,
                    "只剩中立站点时释放跳转策略");
                service.UndoLastChange();
                Equal(2, policies.GetSiteRedirect().DwordValue, "撤销删除时恢复原策略");
                True(service.GetState().ManagesSiteRedirect, "恢复跳转策略归属");
                service.RemoveSites(oa);
                policies.Set(RegistryHive.LocalMachine, RegistryPolicyService.SiteRedirectName,
                    RegistryPolicyService.KeepInPageNavigations);
                service.RemoveSites(login);
                True(!File.Exists(service.Paths.State) && policies.GetSiteRedirect().Exists,
                    "删除最后一条中立规则时保留后来设置的外部策略");
            });
            Run("添加过程中出现外部跳转策略时回滚整站并保留外部值", delegate
            {
                MemoryPolicies policies = new MemoryPolicies();
                TransactionService service = new TransactionService(Path.Combine(root, "redirect-race"), policies, null);
                policies.AfterSiteListWrite = delegate
                {
                    policies.Set(RegistryHive.LocalMachine, RegistryPolicyService.SiteRedirectName,
                        RegistryPolicyService.KeepInPageNavigations);
                };
                Func<OperationResult> add = delegate { return service.AddSites(new[] { "oa.example.com/login" },
                    "Default", true, matchWholeSite: true); };
                Throws(add, "写入前出现外部策略时停止接管");
                True(!File.Exists(service.Paths.State) && !File.Exists(service.Paths.Xml), "首次添加回滚到空状态");
                True(!policies.GetInitialListDelay().Exists && !policies.GetSnapshot(RegistryHive.LocalMachine,
                    RegistryPolicyService.EdgePolicySubKey, RegistryPolicyService.SiteListName).Exists, "撤回本次写入的策略");
                Equal(0, policies.RedirectWrites, "回滚不移除外部写入的相同值");
                Equal(2, policies.GetSiteRedirect().DwordValue, "外部策略继续生效");
                policies.AfterSiteListWrite = null;
                True(add().Changed && !service.GetState().ManagesSiteRedirect, "重试时仅接管整站");
            });
            Run("登录跳转写入失败后完整回滚", delegate
            {
                MemoryPolicies policies = new MemoryPolicies();
                TransactionService service = new TransactionService(Path.Combine(root, "repair-rollback"), policies, null);
                service.AddSites(new[] { "oa.example.com/login" }, "Default", false);
                string oldXml = File.ReadAllText(service.Paths.Xml);
                AppState oldState = service.GetState();
                policies.FailNextRedirectWrite = true;
                Func<OperationResult> addDomain = delegate { return service.AddSites(new[] { "oa.example.com/login" },
                    "Default", true, matchWholeSite: true); };
                Throws(addDomain, "模拟策略写入后失败");
                True(!policies.GetSiteRedirect().Exists, "释放刚写入的跳转策略");
                Equal(oldXml, File.ReadAllText(service.Paths.Xml), "XML 回滚");
                Equal(oldState.ManagedSiteListValue, service.GetState().ManagedSiteListValue, "发布地址回滚");
                True(!service.GetState().ManagesSiteRedirect, "状态归属回滚");
                True(addDomain().Version > oldState.CurrentVersion + 1, "失败版本不复用");
            });
            Run("整站升级中断恢复和外部变更保护", delegate
            {
                MemoryPolicies policies = new MemoryPolicies();
                TransactionService service = new TransactionService(Path.Combine(root, "repair-interrupted"), policies, null);
                service.AddSites(new[] { "oa.example.com/login" }, "Default", false);
                OperationResult add = service.AddSites(new[] { "oa.example.com/login" }, "Default", true, matchWholeSite: true);
                AppState applying = service.GetState();
                applying.Phase = "Applying";
                applying.PendingTransaction = add.BackupManifest;
                applying.PendingSiteListValue = applying.ManagedSiteListValue;
                JsonFileStore.WriteAtomic(service.Paths.State, applying);
                policies.Set(RegistryHive.LocalMachine, RegistryPolicyService.SiteRedirectName,
                    new RegistryValueSnapshot { Exists = true, Kind = (int)RegistryValueKind.DWord, DwordValue = 0 });
                Throws(service.RecoverInterruptedTransaction, "不能覆盖中断后的外部修改");
                Equal(0, policies.GetSiteRedirect().DwordValue, "保护外部值");
                Equal("Applying", service.GetState().Phase, "保留待恢复状态");
                policies.Set(RegistryHive.LocalMachine, RegistryPolicyService.SiteRedirectName,
                    RegistryPolicyService.KeepInPageNavigations);
                OperationResult recovered = service.RecoverInterruptedTransaction();
                True(recovered.Version > add.Version, "恢复后发布新版本");
                True(!policies.GetSiteRedirect().Exists && !service.GetState().ManagesSiteRedirect,
                    "恢复整站升级前的策略和归属");
                Equal("oa.example.com/login", service.GetSites().Single().Url, "恢复原路径规则");
            });
            Run("默认跳转策略的基线恢复和删除中断恢复", delegate
            {
                MemoryPolicies policies = new MemoryPolicies();
                TransactionService service = new TransactionService(Path.Combine(root, "deactivation-interrupted"), policies, null);
                service.AddSites(new[] { "oa.example.com" }, "Default", true, matchWholeSite: true);
                AppState applying = service.GetState();
                OperationResult remove = service.RemoveSites(new[] { "oa.example.com" });
                applying.Phase = "Applying";
                applying.PendingTransaction = remove.BackupManifest;
                applying.PendingSiteListValue = null;
                JsonFileStore.WriteAtomic(service.Paths.State, applying);
                OperationResult recovered = service.RecoverInterruptedTransaction();
                True(recovered.Version > remove.Version, "删除中断恢复后版本递增");
                Equal(2, policies.GetSiteRedirect().DwordValue, "恢复删除前的跳转策略");
                True(service.GetState().ManagesSiteRedirect, "恢复策略归属");
                service.RestoreBaseline();
                True(!policies.GetSiteRedirect().Exists && !File.Exists(service.Paths.State), "完整恢复原始状态");
            });

            Console.WriteLine();
            Console.WriteLine(
                "CompatBridge C# tests: passed={0}, failed={1}",
                _passed,
                _failed);
            Console.WriteLine("Artifacts: " + root);
            return _failed == 0 ? 0 : 1;
        }

        private static void Run(string name, Action body)
        {
            try
            {
                body();
                _passed++;
                Console.WriteLine("[PASS] " + name);
            }
            catch (Exception error)
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name);
                Console.WriteLine("       " + error.Message);
            }
        }

        private static void True(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static void Throws(Func<OperationResult> action, string message)
        {
            bool failed = false;
            try { action(); }
            catch (InvalidOperationException) { failed = true; }
            True(failed, message);
        }

        // Policy tests exercise real XML/state/backup transactions with an
        // in-memory registry, never the machine's Edge configuration.
        private sealed class MemoryPolicies : RegistryPolicyService
        {
            private readonly Dictionary<string, RegistryValueSnapshot> _values =
                new Dictionary<string, RegistryValueSnapshot>();
            public bool FailNextRedirectWrite;
            public bool FailNextSiteListWrite;
            public int RedirectWrites;
            public string EdgeVersion = "92.0.902.67";
            public Action AfterSiteListWrite;

            public void Set(RegistryHive hive, string name, RegistryValueSnapshot value)
            {
                _values[hive + ":" + name] = value;
            }

            public override RegistryValueSnapshot GetSnapshot(RegistryHive hive, string subKey, string name)
            {
                RegistryValueSnapshot value;
                return _values.TryGetValue(hive + ":" + name, out value) ? value : new RegistryValueSnapshot();
            }

            public override void Restore(string name, RegistryValueSnapshot snapshot)
            {
                Set(RegistryHive.LocalMachine, name, snapshot);
                if (name == SiteRedirectName) { RedirectWrites++; }
                if (name == SiteRedirectName && FailNextRedirectWrite)
                {
                    FailNextRedirectWrite = false;
                    throw new IOException("Simulated failure after registry write");
                }
            }

            public override void SetManagedPolicies(string value)
            {
                Restore(IntegrationLevelName, new RegistryValueSnapshot
                    { Exists = true, Kind = (int)RegistryValueKind.DWord, DwordValue = 1 });
                Restore(SiteListName, new RegistryValueSnapshot
                    { Exists = true, Kind = (int)RegistryValueKind.String, StringValue = value });
                if (AfterSiteListWrite != null) { AfterSiteListWrite(); }
                if (FailNextSiteListWrite)
                {
                    FailNextSiteListWrite = false;
                    throw new IOException("Simulated failure after site list policy write");
                }
            }

            public override EnvironmentStatus GetEnvironmentStatus(RuntimePaths paths)
            {
                AppState state = File.Exists(paths.State) ? JsonFileStore.Read<AppState>(paths.State) : null;
                return new EnvironmentStatus
                {
                    IsWindows = true, IsAdministrator = true, IsSupported = true,
                    EdgeInstalled = true, EdgeSystemInstalled = true, EdgeVersion = this.EdgeVersion,
                    SupportIssues = new List<string>(), Conflicts = new List<string>(),
                    ManagedVersion = state == null ? 0 : state.CurrentVersion,
                    StatePhase = state == null ? null : state.Phase,
                    IsManaged = state != null && state.Phase == "Active",
                    PublishedSiteListValue = state == null ? null : state.ManagedSiteListValue
                };
            }
        }

        private static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException(
                    string.Format(
                        "{0}。期望：[{1}]；实际：[{2}]",
                        message,
                        expected,
                        actual));
            }
        }
    }
}
