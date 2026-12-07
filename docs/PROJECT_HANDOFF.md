# CompatBridge 项目交接文档

最后更新：2026-11-18<br>
当前公开版本：`v0.3.5-preview`<br>
GitHub：<https://github.com/BaiQue3rL/CompatBridge>

## 1. 项目定位

CompatBridge（中文名“兼容桥”）用于管理 Microsoft Edge IE 模式站点。

目标用户是仍需使用 IE11 内核访问 OA、ERP、CRM 等旧系统的 Windows 用户。
Edge 手工添加的本地 IE 模式站点默认会在 30 天后失效，因此本工具采用微软官方：

- Enterprise Mode Site List v2 XML；
- `InternetExplorerIntegrationLevel` Edge 策略；
- `InternetExplorerIntegrationSiteList` Edge 策略。

本项目不修改 Edge 用户配置，不模拟点击，也不依赖临时 IE 模式列表。

## 2. 当前用户体验

正式 GUI 已有以下流程：

1. 单个添加：输入域名、IP 或 URL，点击“添加”；
2. 单个删除：在当前列表中找到网址，点击该行“删除”；
3. 批量添加：点击次级入口“批量添加”，支持：
   - 多行粘贴；
   - 从 Excel 复制一列；
   - TXT/CSV 导入（CSV 读取第一列）；
   - 预览可添加、已存在、重复、非法及冲突项；
   - 只写入有效的新网址；
4. “诊断与恢复”可核对本地发布版本、撤销上次变更及恢复初始状态。检测到中断时提供恢复入口。

单条添加保留原网址供复制。批量添加的“登录中转（跟随当前模式）”生成中立站点规则。

默认添加为整站规则：即使输入 `https://xxx.com/login`，也保存为 `xxx.com`，
保留显式端口，忽略路径；普通 IE 模式条目设置 `allow-redirect="true"`，确保从
重定向链进入该站点也使用 IE 模式。不会把输入的子域名提升到上级域名。
批量添加中的“仅匹配输入路径”默认未选，选中后保留原来的路径范围。
重新添加旧站点时，在同一事务中合并同主机、同显式端口且兼容模式/打开模式相同的
旧路径规则；不同兼容模式或中立规则会报告冲突，不静默覆盖，其他主机/端口保留。

2026-11-18 用户在实际 OA 上确认，整站添加后，登录及登录后原先报错的操作已恢复。

单条或批量添加普通 IE 模式整站时，在同一事务中启用
`InternetExplorerIntegrationSiteRedirect=2`。重新添加已有整站也会补齐这项策略。
重启 Edge 后，所有 IE 模式页面通过表单、脚本或链接前往列表外地址时继续使用 IE 模式。
接管条件为 Edge 81 及以上且 HKLM、HKCU 均未配置该策略。其他情况沿用已有跳转设置，
仍可添加整站。单独添加中立站点或仅匹配输入路径时保留原策略状态。
撤销、回滚和中断恢复会还原相应的规则与策略归属。删除最后一条 IE 规则或恢复基线时释放接管的跳转策略。

自动诊断日志默认写入用户“文档”文件夹的 `CompatBridge\Logs`，每次启动单独生成
UTF-8 `.jsonl`，记录程序文件哈希、环境、HKLM/HKCU 相关策略、规则、事务结果和异常。
事务日志及版本序列仍保留在 ProgramData，诊断日志写入失败不会导致策略事务回滚。
可在诊断窗口更改本次运行的日志目录；URL 用户信息、查询和片段在诊断日志中脱敏。
普通程序日志无法直接捕获网页请求，诊断窗口提供 Edge `edge://net-export` 采集步骤。

已经移除了不能可靠进入对应 Edge 内部页面的“检查 Edge 策略”和
“检查 IE 模式列表”按钮。

## 3. 输入与 XML 规则

用户可以输入：

- 裸域名；
- IPv4；
- 带 `http://` 或 `https://` 的 URL；
- 显式端口和路径。

规范化规则：

- XML 支持 host/IP、可选端口和路径；默认 GUI 添加只保留 host/IP 和显式端口，路径须通过批量选项明确保留；
- 不写入协议、查询字符串或片段；
- 拒绝通配符、凭据、非 HTTP(S) 协议、非法主机和非法端口；
- 当前明确拒绝 IPv6；
- 默认生成 `<open-in>IE11</open-in>`；
- GUI 的普通 IE 模式条目默认添加 `allow-redirect="true"`；
- 默认生成 `<compat-mode>Default</compat-mode>`。

## 4. Edge 策略与运行目录

正式策略位于：

```text
HKLM\SOFTWARE\Policies\Microsoft\Edge
  InternetExplorerIntegrationLevel    REG_DWORD 1
  InternetExplorerIntegrationSiteList REG_SZ    file:///...
```

实际实现或变更前必须重新核对微软当前文档，尤其是 HKLM/HKCU 适用范围和策略优先级。

Edge 84 及以上且原策略未配置时，兼容桥还会设置
`DelayNavigationsForInitialSiteListDownload`，首次打开页面时等待初始列表。
该策略随兼容桥接管状态备份和恢复。有旧缓存的 Edge 需要在
`edge://compat/enterprise` 核对新版本，必要时选择“强制更新”。

正式运行数据位于：

```text
C:\ProgramData\CompatBridge\
├── sites.xml
├── state.json
├── published\
├── backups\
└── logs\
```

## 5. 最重要的已解决问题

### 删除后仍然是 IE 模式

曾出现删除 `www.baidu.com` 后，新访问仍然进入 IE 模式。根因不只是 XML 内容，
还包括 Edge 对站点列表地址和版本的缓存。

当前修复：

- 每次添加、删除、撤销和恢复都使用更高的 Site List 版本；
- 历史最高版本会从状态、当前 XML、备份和日志中恢复；
- 每个版本发布到独立的 `published/sites-vN.xml`；
- 每次变更同步更新策略指向的新文件地址；
- 删除最后一个站点时恢复基线注册表，而不是继续发布空列表；
- 重复添加已有站点时重新发布更高版本，而不是静默返回。

不要将这些逻辑简化回“覆盖同一个 sites.xml”或允许版本倒退，否则问题会复现。

### Edge 92 的程序内重启

在 Edge 92.0.902.67 中，外部启动 `msedge.exe edge://restart` 实测只打开新标签页，
原浏览器进程仍在运行，策略仍需真正重启后才能生效。

当前在用户确认后，通过 `CloseMainWindow` 请求关闭当前 Windows 会话内的 Edge
窗口，等待进程退出后再正常启动。每个窗口只请求关闭一次；20 秒内未完全退出时
提示用户处理关闭提示或托盘后台进程，不强制结束进程，也不报告重启成功。

### 安全恢复

- 首次修改前保存工具接管前的精确注册表快照；
- 每次变更前备份 XML、状态和注册表；
- XML 和 JSON 原子写入；
- 中断事务可识别和恢复；
- 支持撤销上次变更和完整恢复初始状态；
- 外部 GPO、Intune、M365 Cloud Site List、HKCU 冲突或不属于本工具的 HKLM
  策略均为阻止性冲突，不能静默覆盖。

## 6. 代码结构

```text
src/CompatBridge.WinForms/
  MainForm.cs                 简化后的主窗口
  BulkAddForm.cs              批量添加、导入与预览
  DiagnosticsForm.cs          诊断、撤销、基线恢复
    EdgeRestartService.cs       确认后的正常关闭与重启
  Program.cs                  程序入口和烟雾测试入口
  Core/
    InputNormalizer.cs        URL 解析与规范化
    SiteInputFileReader.cs    TXT/CSV 第一列导入
    SiteListService.cs        Site List v2 XML 读写
    RegistryPolicyService.cs  Edge 策略、环境和冲突检查
    TransactionService.cs     事务、备份、添加、删除、恢复
    VersionSequenceService.cs 单调递增版本序列
    JsonFileStore.cs          原子 JSON 存储
    DiagnosticLog.cs          用户文档中的会话诊断日志
    Models.cs                 数据模型和当前版本

src/CompatBridge.PowerShell/  功能验证原型
tests/                        C# 核心测试和 PowerShell 回归测试
build/Build-Portable.ps1      构建单 EXE 和绿色版 ZIP
build/Build-Logo.ps1          从精确几何生成 PNG/ICO
assets/                       正式 Logo、SVG 和 ICO
docs/images/                  GitHub README 软件截图
```

## 7. 构建与测试

程序目标：C# WinForms、.NET Framework 4.8、AnyCPU、单 EXE。

构建：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build\Build-Portable.ps1
```

构建脚本会：

- 使用系统 .NET Framework C# 编译器；
- 编译 `CompatBridge.exe`；
- 编译并运行 C# 核心测试；
- 复制绿色版说明；
- 生成 SHA-256；
- 生成版本化 ZIP。

额外回归：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Run-Tests.ps1
.\artifacts\portable\CompatBridge.exe --smoke-test
```

最后一次验证结果：

- C# 核心测试：35/35，覆盖整站规则合并、登录跳转的自动配置、外部策略保护、撤销和中断恢复。
- PowerShell 回归测试：22/22；
- WinForms 启动烟雾测试：通过；
- EXE 内嵌图标左右像素差异：0；
- ICO 含 16、20、24、32、40、48、64、128、256 px 九层。

## 8. 品牌和 GitHub 状态

当前 Logo 是严格左右镜像的桥梁/兼容环图形：

- 蓝色 `#0067B8`；
- 青色 `#00A4C7`；
- 配色关联 Microsoft/Edge 生态，但不复制 Edge、IE 或 Windows 商标轮廓；
- `assets/compatbridge-logo.svg` 是正式矢量源文件；
- `build/Build-Logo.ps1 -Promote` 可重新生成正式 PNG 和多尺寸 ICO。

GitHub README 已包含：

- 主界面与批量添加截图；
- 运行要求、输入格式及操作说明；
- 版本、Windows、.NET 和 MIT 徽章。

仓库 Topics 已覆盖 `microsoft-edge`、`edge-ie-mode`、`edge-compatibility`、
`enterprise-mode-site-list`、`ie11`、`windows-10`、`windows-11` 等。

## 9. 发布历史

- `v0.3.4-preview`：恢复批量添加入口；
- `v0.3.5-preview`：采用严格对称 Logo；
- GitHub PR #1：对称 Logo 与 v0.3.5；
- GitHub PR #2：搜索优化和软件截图。

除非用户明确要求，不要仅因文档、截图或仓库 Topics 改动而提升程序版本。

## 10. 迁移状态与下一位 Agent 的启动清单

2026-08-22 已将干净项目副本迁移到：

```text
E:\CompatBridge
```

迁移副本包含 Git 历史、`main` 分支和发布标签，不包含依赖、开发环境、`.tmp` 或
`artifacts`。远程地址仍为 GitHub 仓库。

E 盘文件系统当前不记录文件所有者，因此直接在该盘使用 Git 时可能需要：

```powershell
git config --global --add safe.directory E:/CompatBridge
```

新 Agent 开始工作时应依次执行：

1. 阅读根目录 `AGENTS.md` 和本文；
2. 运行 `git status -sb`，确认用户已有改动；
3. 查看 `src/CompatBridge.WinForms/Core/Models.cs` 中的当前版本；
4. 如需改变策略行为，先查微软当前官方文档；
5. 修改后运行完整构建、PowerShell 回归和烟雾测试；
6. 只有用户明确要求发布时，才提交、推送或创建新 Release。

## 11. 仍需注意的限制

- 当前 EXE 未进行商业代码签名，SmartScreen 可能显示“未知发布者”；
- IPv6 尚未支持；
- Edge 内部 `edge://` 页面不能被程序中的普通按钮可靠打开到指定设置位置，
  因此相关按钮已移除；
- 不要把测试截图中的示例域名当成真实策略目标；
- 大规模多机部署尚未实现，未来可考虑 HTTPS 中央站点列表配合 GPO/Intune。

登录跳转策略及网络诊断参考（2026-11-18 核对）：

- <https://learn.microsoft.com/en-us/deployedge/microsoft-edge-policies/InternetExplorerIntegrationSiteRedirect>
- <https://learn.microsoft.com/en-us/deployedge/edge-ie-mode-site-list-manager>
- <https://learn.microsoft.com/en-us/deployedge/edge-ie-mode-faq#incomplete-neutral-site-configurations>
