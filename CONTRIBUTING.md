# 参与 NightPrint

[项目首页](README.md) · [图文指南](docs/README.md) · [安全反馈](SECURITY.md)

## 报告问题

先在 [Issues](https://github.com/NightShiftDev007/NightPrint/issues) 搜索相同现象。提交 [Bug 报告](https://github.com/NightShiftDev007/NightPrint/issues/new?template=bug_report.yml)时，请提供以下信息。

- 在「设置 → 关于 NightPrint」查看版本号，注明安装版或自行构建、Windows 10 / 11 版本和系统架构。
- 说明文件格式、页数、份数、选页和排版设置。设备相关问题请附打印机型号、驱动版本和系统队列状态。
- 给出最短复现步骤、期望结果和实际结果。区分预览、直接导出 PDF、提交到 Windows 和实际出纸这几个环节。
- 如需日志，通过「设置 → 关于 NightPrint → 打开日志目录」查找，只附故障时间附近的相关片段。请遮盖个人路径、文件内容、客户信息、打印机地址和凭据。

请使用自制示例文件复现问题。任务文件、历史 CSV 和截图都可能包含原文件路径或业务数据。安全漏洞请按[安全反馈](SECURITY.md)私下报告。

## 功能建议

在[功能建议](https://github.com/NightShiftDev007/NightPrint/issues/new?template=feature_request.yml)中说明打印场景、文件规模、目前的操作、希望得到的结果以及可接受的替代方式。请区分系统右键打印、NightPrint 队列和其他应用内的打印。批量上传、云端转换、捆绑推广和绕过许可证的需求不在项目范围内。

## 构建与验证

在 Windows x64 上使用 .NET 8 SDK 和 PowerShell 7。NightPrint 桌面工程在 `prototypes/Argus`，请从仓库根目录构建 `prototypes/NightPrint.sln`。部分文档转换还需本机 WPS 或 Microsoft Office。

```powershell
dotnet build prototypes/NightPrint.sln -c Release
dotnet publish prototypes/Argus/NightPrint.csproj -c Release -o artifacts/portable
```

便携目录使用 .NET 8 桌面运行时。运行 `.\artifacts\portable\NightPrint.exe` 可手工检查。不要在个人数据目录或正在使用的安装目录内发布。涉及程序行为的更改请运行[离线回归测试](prototypes/Argus/README.md#离线验证)，在 PR 中分别注明离线检查、Office 兼容性和真实设备验证情况。

### 生成安装包

使用 Inno Setup 6.7.3，将 `ISCC.exe` 加入 PATH 或用 `-Iscc` 指定路径。

```powershell
pwsh -File packaging/build.ps1
```

脚本生成包含 .NET 8 运行时的 win-x64 安装包，核对依赖、OCR 文件和简体中文安装文案，输出 `artifacts/NightPrint-<版本>-win-x64-Setup.exe` 及 `artifacts/SHA256SUMS.txt`。指定 `-ChineseLanguage` 时也会校验文件哈希。请勿提交构建产物和个人数据。

### 更新应用图标

NightPrint 的[标准图标](prototypes/Argus/Assets/NightPrint.svg)和[小尺寸图标](prototypes/Argus/Assets/NightPrint-small.svg)保存在 `prototypes/Argus/Assets`。修改矢量稿后，在可加载 `sharp` 的 Node.js 环境运行 `node packaging/icons.cjs`，同步提交生成的两个 PNG 和多尺寸 ICO。常规构建直接使用仓库中的图标，无需安装 Node.js。

## 提交变更

1. Fork 后从 `main` 新建分支。保持现有 C# 和 XAML 风格，避免无关格式化。
2. 提交信息可写成 `fix: 修复选页范围校验`、`feat: 增加打印模板` 或 `docs: 更新设置指南`。
3. 界面变更请同步中英文文案、[使用手册](prototypes/Argus/README.md)和[图文指南](docs/README.md)。只使用示例数据截图，核对正式版按钮、路径、菜单和隐私信息。离线测试包含模拟状态，请勿将模拟打印界面当成正式队列。
4. 发起 PR 时写清改动范围、验证步骤和限制。仅修改文档时请检查相对链接、标题锚点、截图和命令。

## 许可证

项目沿用 [GNU GPLv3](LICENSE)。请确保有权按相同许可提交代码，保留 PrintPile 的来源和版权说明，以及界面灵感来自 Argus 的说明。
