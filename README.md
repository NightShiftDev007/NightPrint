# 夜印 NightPrint

**基于 [PrintPile](https://github.com/xmmtr/printpile) 二次开发的 Windows 批量打印工具，界面设计灵感来自 Argus。**

在一个队列里整理 PDF、Word、Excel、PPT、图片和文本。可先核对每张纸的正反面，再整套打印、拼版或导出可搜索的 PDF。文档转换和 OCR 在本机完成。

[下载 Windows x64 安装包](https://github.com/NightShiftDev007/NightPrint/releases/latest) · [使用手册](prototypes/Argus/README.md) · [提交问题](https://github.com/NightShiftDev007/NightPrint/issues) · [贡献指南](CONTRIBUTING.md)

![批量打印队列与逐页预览](docs/screenshots/nightprint-queue.png)

## 安装与第一次打印

1. 在 [Releases](https://github.com/NightShiftDev007/NightPrint/releases) 中下载以 `win-x64-Setup.exe` 结尾的安装包。支持 Windows 10 / 11 x64，内含 .NET 8 桌面运行时与简体中文、英文离线 OCR 模型。
2. 运行安装程序，可选择创建桌面快捷方式和资源管理器右键菜单。安装范围为当前 Windows 用户。安装包目前没有代码签名，可用同一发布页的 `SHA256SUMS.txt` 核对文件。
3. 首次启动会进入设置向导。核对系统集成、保存位置和 AI 访问，或直接使用默认设置。之后进入空白队列或恢复上次任务。确认打印会向 Windows 提交真实任务。
4. 使用 Windows 右键菜单「加入夜印打印队列」时，文件会加入本机队列。Windows 11 可在「显示更多选项」里查找。工具箱内可以移除菜单。
5. 如需将系统现有的「打印」改为先进入夜印，打开「设置 → Windows 集成 → 接管系统右键『打印』」，核对文件类型后应用。默认关闭。仅支持标准的文件关联命令，关闭或卸载时会尝试恢复原有命令。此选项不修改双击打开方式和默认打印机。

安装版默认保存位置为 `%LOCALAPPDATA%\NightPrint`。首次设置或「设置 → 数据与历史」中只需选择一次根目录，夜印自动分类存放数据、历史、PDF 输出、日志和缓存。启动配置保留在默认位置，用于定位数据及管理权限。卸载时保留个人配置、队列和历史。更新请通过本仓库 Releases 下载，程序不会自动安装上游版本。

![夜印首次配置向导](docs/screenshots/nightprint-welcome.png)

### 本地 AI 访问

「设置 → AI 访问」默认关闭。手动开启后，可使用「使用说明与配置」复制本机 MCP 配置。夜印保持运行时，当前 Windows 用户下的客户端可读取队列数量、近 30 天按日汇总的任务状态和打印用量。接口不会返回文件名、路径、文档正文或打印机地址，也不能提交打印和修改设置。客户端如何使用返回的统计取决于其自身配置。

## 常用功能

| 场景 | 操作 |
| --- | --- |
| 会议资料、合同、投标文件 | 按文件、整套或分组打印，支持封面、目录、分隔页、页眉页脚和连续编号 |
| 发票、证件、照片 | 跨文件拼版、毫米尺寸、裁剪、四角校正、用途水印、发票核对与 CSV 汇总 |
| 扫描件与电子文档 | 离线识别、提取文字、导出 TXT、生成可搜索 PDF，支持保留已有文字、链接和常用表单 |
| 大批量任务 | 批量修改参数、规则匹配、整批预览、空白页检查、试打、暂停、补打、续打和用量统计 |
| 打印机管理 | 设备偏好、纸盒、校准、手动双面和多设备分配 |
| 重复工作 | 打印模板、保存和恢复任务、历史重打、文件夹监视 |

![打印工具箱](docs/screenshots/nightprint-tools.png)

## 使用边界

- 复杂 Office 文档可能需要本机的 WPS 或 Microsoft Office。离线 OCR 依赖 x64 Visual C++ 运行库，识别结果请核对。
- 工具箱排版输出为固定版面图像。需要保留可搜索文字或表单时，从批量打印页的导出菜单选择「保留文字与交互」。原始数字签名请用「原件副本」。
- 启用文件夹监视后，新文件可能按规则自动打印。已提交只表示交给系统打印队列，实际出纸以设备反馈为准。

## 从源码构建

使用 Windows x64、.NET 8 SDK 和 PowerShell 7。新版桌面入口在 `prototypes/Argus`。

```powershell
dotnet build prototypes/NightPrint.sln -c Release
dotnet publish prototypes/Argus/NightPrint.csproj -c Release -o artifacts/portable
.\artifacts\portable\NightPrint.exe
```

安装包使用 Inno Setup 6.7.3 构建。将 ISCC.exe 加入 PATH，或为脚本传入 `-Iscc` 路径。脚本会下载并核对固定版本的简体中文安装文案，输出安装包和 SHA-256 清单。

```powershell
pwsh -File packaging/build.ps1
```

[完整手册](prototypes/Argus/README.md)包含离线回归测试方法。

## 项目来源与许可

本项目由 [NightShiftDev007](https://github.com/NightShiftDev007) 独立维护，基于 [xmmtr/printpile 1.2.2](https://github.com/xmmtr/printpile/tree/55567d789366c654268bce06b37192e23e9aa35b) 二次开发，保留上游提交历史和版权说明。**界面设计灵感来自 Argus**。本项目与上游 PrintPile、Argus 各自独立，版本号和下载渠道分开。

源代码沿用 [GNU GPLv3](LICENSE)。第三方组件说明见 [上游 NOTICE](BatchPrintCN-WPF/NOTICE)、[本版声明](packaging/NIGHTPRINT-NOTICE.txt) 和 [OCR 模型说明](prototypes/Argus/tessdata/NOTICE.txt)。
