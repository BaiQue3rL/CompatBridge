# CompatBridge Agent Instructions

开始处理本项目之前，必须完整阅读
[`docs/PROJECT_HANDOFF.md`](docs/PROJECT_HANDOFF.md)。

## 项目目标

CompatBridge（兼容桥）是 Windows 上的 Microsoft Edge IE 模式站点管理工具。
核心体验必须保持简单：

- 单个添加：输入网址 → 添加 → 完成；
- 单个删除：找到网址 → 删除 → 完成；
- 批量添加放在次级入口，不干扰主流程。

## 不可破坏的技术边界

- 只使用微软官方 Enterprise Mode Site List v2 与 Edge 策略；
- 不修改 Edge 用户数据，不模拟浏览器点击；
- 不通过临时 IE 模式列表或 `expires` 延期；
- 修改策略/XML 前必须备份，写入必须可回滚；
- 不得静默覆盖单位现有 GPO、Intune、Cloud Site List 或外部策略；
- 不得未经用户确认强杀或重启 Edge；
- 删除最后一个站点时，必须恢复 CompatBridge 接管前的策略状态；
- Site List 版本必须持续递增，不能因撤销或恢复而倒退；
- 每次策略变更使用新的版本化 XML 发布地址，避免 Edge 复用旧缓存。

## 开发约束

- 正式程序为 C# WinForms、.NET Framework 4.8、AnyCPU 单 EXE；
- PowerShell 目录是功能验证原型，不应简单封装成正式 EXE；
- 运行数据位于 `C:\ProgramData\CompatBridge`；
- SDK、包缓存和临时开发环境应集中放在仓库之外的单一目录，不要散落；
- 构建产物只进入仓库的 `artifacts`（已被 Git 忽略）；
- 未经用户明确要求，不要修改版本号或创建 GitHub Release；
- 修改策略行为时，应重新核对微软当前官方文档。

## 每次改动后的最低验证

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build\Build-Portable.ps1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\tests\Run-Tests.ps1
.\artifacts\portable\CompatBridge.exe --smoke-test
```

不要在没有明确授权的情况下用真实站点修改本机 Edge 策略。界面截图和布局测试应
使用隔离测试目录及内存中的示例数据。
