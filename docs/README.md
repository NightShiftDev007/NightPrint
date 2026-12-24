# NightPrint 图文指南

适用于 Windows 10 / 11 x64 上的 NightPrint v1.0.4。截图来自正式版，文件、打印历史、设备和目录均为示例。第一次启动时队列为空。

[下载安装包](https://github.com/NightShiftDev007/NightPrint/releases/latest) · [首次配置与设置](settings.md) · [完整使用手册](../prototypes/Argus/README.md) · [更新日志](../CHANGELOG.md)

## 校验安装包

在[同一个发布页](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.4)下载 `NightPrint-1.0.4-win-x64-Setup.exe` 和 `SHA256SUMS.txt`，放在同一个文件夹。在该文件夹打开 PowerShell，执行以下命令。

```powershell
$hash = (Get-FileHash -Algorithm SHA256 -LiteralPath .\NightPrint-1.0.4-win-x64-Setup.exe).Hash
$hash -eq ((Get-Content -LiteralPath .\SHA256SUMS.txt -TotalCount 1) -split '\s+')[0]
```

显示 `True` 表示文件与清单一致。若显示 `False` 或读取失败，请停止安装，检查版本和下载文件。此版本未签名，哈希校验不能证明发布者身份。

## 安装与升级

退出旧版 NightPrint，包括托盘中的实例，再运行安装包。已有安装版建议沿用原安装目录。若之前使用便携预览版，请先备份原目录中的任务、模板和历史。安装版默认使用独立的数据目录，可在[数据与历史](settings.md#数据与历史)中核对位置。

启动后在「设置 → 关于 NightPrint」中核对版本。v1.0.4 的窗口、托盘、快捷方式和安装程序统一显示 NightPrint，保留蓝色打印机、月牙和星光图标。已启用文件夹监视时，请先确认监视路径与目标设备。

![NightPrint 正式版的应用图标、版本号与项目来源](screenshots/nightprint-about.png)

## 从导入到出纸

1. 安装后可先选「使用默认设置」。以后从「设置 → 权限与引导 → 重新配置」打开向导。
2. 在「批量打印」按 `Ctrl+O` 选文件，或拖入整个文件夹。文件夹会包含子目录，打印前请检查勾选范围。行首手柄可拖动排序。
3. 设置页码、份数和底部打印参数。单击文件行查看预览。放大预览不会改变实际打印比例。
4. 点「整批预览」核对每张纸的正反面，点击预览面可定位原页。用「打印检查」查看重复内容、空白页和版面提醒，再决定是否排除页面。
5. 大批量任务建议先在「打印工具箱 → 试打」核对方向和装订边。确认设备和份数后再提交剩余任务。

![整批预览按纸张展示每张纸的正反面](screenshots/nightprint-preview.png)

## 三种常见任务

### 把几份资料印在同一张纸上

先勾选来源文件，进入「打印工具箱 → 跨文件拼版」。选行列、间距和方向，核对右侧成品预览。下图为每面四页。不同设备、纸盒或颜色要求可能导致自动分面。

![跨文件拼版的行列设置与成品预览](screenshots/nightprint-grid.png)

### 把扫描件变成可搜索的 PDF

点打印按钮旁的箭头，选「导出合并 PDF」，将「PDF 类型」设为「保留文字与交互」，再勾选「离线 OCR」。已有文字层的页面会跳过识别。若只想复制当前页文字，可直接点预览区的「OCR」。[比较三种 PDF 输出方式](../prototypes/Argus/README.md#pdf-导出)

![导出合并 PDF 时选择保留文字与交互并勾选离线 OCR](screenshots/nightprint-export.png)

### 从历史中重打

打开「打印历史」，按时间、设备和状态筛选，再点一条记录展开。保留任务参数的记录可以「加入队列」「按原参数重打」或「加载整批」。整批加载会替换当前队列。请保留源文件，重打前核对当前打印机。

![展开历史记录查看参数、页码与重打操作](screenshots/nightprint-history.png)

## 常见问题

| 问题 | 处理方法 |
| --- | --- |
| 为什么没有「演示 / 本机」切换？ | 正式版直接使用本机队列。练习排版时可用整批预览或直接导出 PDF。 |
| 原稿内容靠近纸边怎么办？ | 「版面体检」的 5 mm 参考带仅用于核对原稿。普通队列可选「缩放到合适页面」。如果自定义比例有裁切提醒，请检查[输出范围](../prototypes/Argus/README.md#检查与输出)。 |
| 监视文件夹里的表格为什么没有自动打印？ | 多工作表文件需要先勾选工作表并确认。倒计时期间操作过提示，或多条规则指定不同打印机，也会等待手动处理。[查看托盘操作](settings.md#文件夹监视) |
| 右键找不到 NightPrint 或无法接管「打印」？ | Windows 11 先看「显示更多选项」。如未列出可接管类型，可启用独立的[加入队列菜单](settings.md#windows-集成)。 |
| 如何换保存盘？ | 在[数据与历史](settings.md#数据与历史)中更改一次根目录。旧 PDF 和日志留在原位置，目标同名文件优先。 |
| 打印历史为空？ | 检查日期、设备、状态、搜索词、显示条数及当前保存位置。「隐藏记录」只影响显示。 |
| 合并后为什么不能搜索或填写表单？ | 工具箱排版和「打印图像版」都输出图像。请从批量打印页重新导出，选择「保留文字与交互」。 |
| 为什么 OCR 无法启动？ | 检查 x64 Visual C++ 运行库，以及程序目录里的 `x64`、`tessdata` 是否完整。请保留安装包随附的模型。 |
| Excel 分页与原文件不同？ | 先核对选中的工作表、纸张和缩放。复杂 XLSX 可从「快速排版」切换到本机 WPS 或 Excel 再预览。 |
| 已提交却没有出纸？ | 查看 Windows 打印队列、设备在线状态和纸盒。先确认原任务是否仍在排队，避免重复补打。 |
| 如何更新和查日志？ | 「设置 → 关于 NightPrint」提供「查看发布页」和「打开日志目录」。更新前退出 NightPrint，包括托盘内的实例。 |

[返回首页](../README.md) · [报告问题](https://github.com/NightShiftDev007/NightPrint/issues/new/choose) · [安全反馈](../SECURITY.md) · [参与开发](../CONTRIBUTING.md)
