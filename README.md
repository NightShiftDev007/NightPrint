# <img src="prototypes/Argus/Assets/NightPrint.png" width="46" align="center" alt=""> NightPrint

> **当前分支为 macOS 开发预览**，适用于 macOS 13 及以上的 Apple 芯片和 Intel Mac。请先查看 [Mac 版使用说明与功能差异](macOS/README.md)，再从 [GitHub Actions](https://github.com/NightShiftDev007/NightPrint/actions/workflows/macos-preview.yml?query=branch%3Amacos-preview) 下载成功构建的通用 DMG。以下为 Windows 正式版介绍。

把 PDF、Office 文档、图片和文本放进同一个队列，按顺序整套打印，或排在同一张纸上。打印前可逐张核对正反面，也能直接导出可搜索的 PDF。

**[下载 v1.0.6 安装包（Windows x64）](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.6/NightPrint-1.0.6-win-x64-Setup.exe)** · [发布说明与校验文件](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.6) · [全部版本](https://github.com/NightShiftDev007/NightPrint/releases) · [图文指南](docs/README.md) · [完整手册](prototypes/Argus/README.md) · [更新日志](CHANGELOG.md)

![NightPrint 批量打印队列，左侧排列五份文档，右侧预览年度阅读报告](docs/screenshots/nightprint-queue.png)

NightPrint 由 [NightShiftDev007](https://github.com/NightShiftDev007) 基于 [PrintPile](https://github.com/xmmtr/printpile) 二次开发，界面设计灵感来自 **Argus**。文档转换和 OCR 在本机完成。

## v1.0.6 更新

修复了主窗口收进托盘后，右键菜单可能一直停在屏幕上的问题。点击菜单外、切换窗口或按 Esc 即可收起菜单。

**升级前，请按 `Ctrl+S` 保存还要继续处理的队列。** 从 v1.0.5 起，NightPrint 不再自动保存或提示恢复上次队列。打印历史、模板和已保存的任务文件仍可使用。

关闭主窗口时默认询问。想暂时收起窗口，可选「最小化到托盘」，当前队列会保留，监视规则也会继续运行。NightPrint 运行期间图标常驻系统托盘，左键打开窗口，右键可退出。

![NightPrint 关闭时可选择取消、退出程序或最小化到托盘](docs/screenshots/nightprint-close.png)

[查看启动与关闭设置](docs/settings.md#启动与关闭) · [安装与升级](docs/README.md#安装与升级) · [历史安装包与校验清单](CHANGELOG.md#版本下载)

## 文件夹监视与打印检查

**文件夹监视**将同批文件合并到一个托盘提示，显示每份文件的页数和勾选总页数，整批共用一台打印机。普通文件和单工作表文件默认在 3 秒后打印。移入鼠标或操作提示即可停止倒计时。多工作表文件始终等你选表确认，也可以点「在主窗口打开」继续排版。[查看监视规则与选表流程](docs/settings.md#文件夹监视)

![托盘内取消一份文件并为两份工作簿分别选择工作表](docs/screenshots/nightprint-watch-batch.png)

**打印检查**会区分原稿贴边和输出裁切风险。普通队列的适配模式按驱动报告的可打印范围排版。选择原尺寸或自定义比例时仍会检查可能被裁掉的内容。[了解打印边距](prototypes/Argus/README.md#检查与输出)

## 安装与第一次打印

1. 在 Windows 10 或 11 x64 上运行安装包。它为当前用户安装，包含 .NET 8 桌面运行时和简体中文、英文离线 OCR 模型。可选桌面快捷方式和「加入 NightPrint 打印队列」右键菜单。安装包尚未签名，建议先[核对 SHA-256](docs/README.md#校验安装包)。
2. 首次启动时，选择「使用默认设置」即可开始。需要自定义时，按[设置向导](docs/settings.md#首次配置)选择系统集成、保存位置和 AI 访问。普通打印无需管理员权限。
3. 将文件或文件夹拖入「批量打印」，核对勾选项、顺序、页码和份数。蓝色选中行用于编辑，**勾选框决定打印范围**。
4. 在左下角选打印机，设置纸张、单双面和彩色模式。用「整批预览」核对顺序，再点「检查并打印」。点「确认打印」会向 Windows 提交真实任务。

只想生成文件时，点右下角打印按钮旁的箭头，选择「导出合并 PDF」或「分别导出 PDF」。扫描件需要勾选「离线 OCR」才能添加文字层。

## 按任务查找功能

| 要做的事 | 入口 |
| --- | --- |
| 多份会议资料按套出纸、让章节从正面开始 | [整套打印与拼版](prototypes/Argus/README.md#打印工具箱) |
| 证件正反面同纸、发票去重、照片按毫米排版 | [打印工具箱](prototypes/Argus/README.md#打印工具箱) |
| 提取扫描件文字、合并时保留链接和表单 | [离线识别](prototypes/Argus/README.md#离线文字识别) · [PDF 导出](prototypes/Argus/README.md#pdf-导出) |
| 先试打一份、卡纸后补印、手动双面 | [试打、续打和手动双面](prototypes/Argus/README.md#试打续打和手动双面) |
| 保存队列、重打失败项、套用模板 | [队列工具](prototypes/Argus/README.md#队列工具) |
| 更改保存位置、限制历史占用、备份偏好 | [数据与历史](docs/settings.md#数据与历史) · [偏好备份](docs/settings.md#偏好备份) |
| 设置自启动、Windows 右键打印或本机 MCP | [设置指南](docs/settings.md) |

![打印工具箱中的打印与排版、办公工具和设备管理](docs/screenshots/nightprint-tools.png)

## 使用前须知

- 安装版默认将数据保存在 `%LOCALAPPDATA%\NightPrint`。在「设置 → 数据与历史」只需选择一个根目录。卸载后个人数据仍保留。
- 普通右键菜单和接管已有「打印」可分别管理。接管默认关闭，仅支持部分文件类型，文件加入队列后仍需确认。
- 升级前请从托盘退出旧版。已有监视规则可能自动打印新文件，升级后请核对监视目录和目标设备。
- AI 访问默认关闭。开启后同一 Windows 用户下的 MCP 客户端可读取队列和近 30 天的汇总统计，无法通过此接口获取文件名、正文、路径或提交打印。[查看访问范围](docs/settings.md#ai-访问)
- 部分 Office 文档需要 WPS 或 Microsoft Office。OCR 依赖 x64 Visual C++ 运行库。需保持原数字签名时使用「原件副本」，工具箱排版导出会生成图像版。

## 从源码构建

Windows x64 上安装 .NET 8 SDK，在仓库根目录运行以下命令。NightPrint 桌面入口位于 `prototypes/Argus`。

```powershell
dotnet build prototypes/NightPrint.sln -c Release
dotnet publish prototypes/Argus/NightPrint.csproj -c Release -o artifacts/portable
.\artifacts\portable\NightPrint.exe
```

[构建安装包与离线自检](CONTRIBUTING.md#构建与验证) · [常见问题](docs/README.md#常见问题) · [提交问题](https://github.com/NightShiftDev007/NightPrint/issues) · [安全反馈](SECURITY.md)

## 项目来源与许可

NightPrint 基于 [xmmtr/printpile 1.2.2](https://github.com/xmmtr/printpile/tree/55567d789366c654268bce06b37192e23e9aa35b) 独立维护，保留上游提交历史和版权说明。NightPrint、PrintPile 和 Argus 各自独立，请使用本仓库的发布渠道更新 NightPrint。

源代码沿用 [GNU GPLv3](LICENSE)。参阅[上游 NOTICE](BatchPrintCN-WPF/NOTICE)、[本版声明](packaging/NIGHTPRINT-NOTICE.txt)和 [OCR 组件说明](prototypes/Argus/tessdata/NOTICE.txt)。
