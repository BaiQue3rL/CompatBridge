# CompatBridge（兼容桥）— Microsoft Edge IE 模式站点管理工具

<p align="center">
  <img src="assets/compatbridge-logo-final.png" width="112" alt="CompatBridge Logo">
</p>

<p align="center">
  <a href="https://github.com/BaiQue3rL/CompatBridge/releases/tag/v0.3.5-preview"><img src="https://img.shields.io/badge/release-v0.3.5--preview-0067B8" alt="Release v0.3.5-preview"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4" alt="Windows 10/11">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4" alt=".NET Framework 4.8">
  <a href="LICENSE"><img src="https://img.shields.io/github/license/BaiQue3rL/CompatBridge" alt="MIT License"></a>
</p>

管理 Microsoft Edge 的 IE 模式网址，支持添加、删除、批量导入和撤销。

[下载 v0.3.5-preview 绿色版](https://github.com/BaiQue3rL/CompatBridge/releases/tag/v0.3.5-preview)

## 使用方法

1. 解压绿色版 ZIP，双击 `CompatBridge.exe` 并接受管理员权限提示。
2. 输入需要 IE 模式的域名或任意页面网址，点击“添加”，默认对整站生效。删除时点击对应行的“删除”。
3. 保存网页内容并重启 Edge。列表载入后，用「复制原网址」访问。
   若仍使用 Chromium，在 `edge://compat/enterprise` 核对版本，必要时选择「强制更新」。

![兼容桥主界面](docs/images/main-window.png)

“批量添加”支持多行或 Excel 单列粘贴，以及 TXT/CSV 导入（CSV 读取第一列）。
预览后点击“添加有效网址”，添加有效的新网址。
完整网址默认提取域名并保留显式端口，例如 `https://xxx.com/login` 保存为 `xxx.com`，
该站点的登录页和其他路径均使用 IE 模式；原网址保留供访问。
需要限制范围时，在批量添加中勾选“仅匹配输入路径”。
新旧系统共用一个认证域名时，可将该域名添加为「登录中转（跟随当前模式）」。

![批量添加](docs/images/batch-add.png)

“诊断与恢复”可查看环境问题、撤销上次变更或恢复初始状态。
删除最后一个网址也会恢复 CompatBridge 接管前的站点列表和策略。

旧版添加过登录页路径时，在主界面重新添加该网址即可更新为整站规则，并合并相同设置的旧路径规则。
Edge 81 及以上在添加整站时自动配置登录跳转，已有跳转策略时沿用原设置。
重启 Edge 后，该策略让所有 IE 模式页面通过表单或链接前往列表外的网址时继续使用 IE 模式。

程序自动将诊断日志写入用户“文档”文件夹下的 `CompatBridge\Logs`，记录环境、
站点规则、策略快照、操作结果和异常。“诊断与恢复”可打开或更改本次运行的日志目录。
若需定位网页本身的 404 请求，点击“采集网页网络日志”，按提示采集 Edge 网络日志，
并与程序的 `.jsonl` 日志一同提供。

## 运行要求与输入

- Windows 10/11 或相应 Windows Server、.NET Framework 4.8；
- 系统级安装且支持 IE 模式的 Microsoft Edge；
- 本地管理员权限。

网址支持域名、IPv4、HTTP(S) 以及端口和路径。匹配规则只包含主机、端口和路径。
不支持 IPv6、通配符及含用户名或密码的网址。

检测到现有策略冲突时，需先联系管理员处理。
运行数据、备份和日志位于 `C:\ProgramData\CompatBridge`。

## PowerShell 验证原型（开发者）

要求：Windows PowerShell 5.1。

```powershell
# 预览
.\src\CompatBridge.PowerShell\CompatBridge.ps1 preview -InputText @'
oa.example.com
https://erp.example.com:8443/legacy/login?from=edge
192.168.1.20
'@

# 生成 XML
.\src\CompatBridge.PowerShell\CompatBridge.ps1 build `
  -File .\sites.txt `
  -OutputPath .\artifacts\sites.xml

# 检查环境
.\src\CompatBridge.PowerShell\CompatBridge.ps1 status

# 添加与删除
.\src\CompatBridge.PowerShell\CompatBridge.ps1 add -File .\sites.txt
.\src\CompatBridge.PowerShell\CompatBridge.ps1 add -File .\sites.txt -Apply
.\src\CompatBridge.PowerShell\CompatBridge.ps1 remove -File .\remove.txt -Apply

# 撤销与恢复
.\src\CompatBridge.PowerShell\CompatBridge.ps1 undo -Apply
.\src\CompatBridge.PowerShell\CompatBridge.ps1 restore -Apply

# 恢复中断事务
.\src\CompatBridge.PowerShell\CompatBridge.ps1 recover -Apply

# 查看全部命令
.\src\CompatBridge.PowerShell\CompatBridge.ps1 help
```

`add`/`remove` 不带 `-Apply` 时仅预览；`build` 只生成 XML。

真实机器验证步骤见 [docs/REAL_MACHINE_TEST.md](docs/REAL_MACHINE_TEST.md)。
历史验证记录见
[docs/VALIDATION_2026-07-30.md](docs/VALIDATION_2026-07-30.md)。

## 构建与验证

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build\Build-Portable.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Run-Tests.ps1
.\artifacts\portable\CompatBridge.exe --smoke-test
```

输出：

```text
artifacts\portable\CompatBridge.exe
artifacts\portable\使用说明.txt
artifacts\portable\SHA256.txt
artifacts\CompatBridge-portable-v0.3.5-preview.zip
```

## 许可证

本项目使用 [MIT License](LICENSE)。

## 官方依据

- [Configure Internet Explorer integration](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-browser-policies/internetexplorerintegrationlevel)
- [Configure the Enterprise Mode Site List](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-browser-policies/internetexplorerintegrationsitelist)
- [Enterprise Mode schema v.2 guidance](https://learn.microsoft.com/en-us/previous-versions/windows/internet-explorer/ie-it-pro/internet-explorer-11/enterprise-mode/enterprise-mode-schema-version-2-guidance)
- [Local site list for IE mode](https://learn.microsoft.com/en-us/deployedge/edge-ie-mode-local-site-list)
