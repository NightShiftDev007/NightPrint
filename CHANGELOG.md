# NightPrint 更新日志

[最新下载](https://github.com/NightShiftDev007/NightPrint/releases/latest) · [全部发行版](https://github.com/NightShiftDev007/NightPrint/releases) · [图文指南](docs/README.md) · [完整手册](prototypes/Argus/README.md)

## 版本下载

| 版本与说明 | 主要更新 | Windows x64 |
| --- | --- | --- |
| [v1.0.7](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.7) | 修复登录自启后主窗口黑屏，减少启动等待 | [安装包](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.7/NightPrint-1.0.7-win-x64-Setup.exe) · [SHA-256](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.7/SHA256SUMS.txt) |
| [v1.0.6](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.6) | 修复托盘右键菜单无法收起的问题 | [安装包](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.6/NightPrint-1.0.6-win-x64-Setup.exe) · [SHA-256](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.6/SHA256SUMS.txt) |
| [v1.0.5](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.5) | 托盘常驻、关闭方式询问、手动保存队列 | [安装包](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.5/NightPrint-1.0.5-win-x64-Setup.exe) · [SHA-256](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.5/SHA256SUMS.txt) |
| [v1.0.4](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.4) | 产品名称统一为 NightPrint | [安装包](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.4/NightPrint-1.0.4-win-x64-Setup.exe) · [SHA-256](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.4/SHA256SUMS.txt) |
| [v1.0.3](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.3) | 监视文件夹托盘选表、打印边界检查与新图标 | [安装包](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.3/NightPrint-1.0.3-win-x64-Setup.exe) · [SHA-256](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.3/SHA256SUMS.txt) |
| [v1.0.2](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.2) | 统一保存位置与历史管理 | [安装包](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.2/NightPrint-1.0.2-win-x64-Setup.exe) · [SHA-256](https://github.com/NightShiftDev007/NightPrint/releases/download/v1.0.2/SHA256SUMS.txt) |

早期版本仅提供源码标签，可查看 [v1.0.1 源码](https://github.com/NightShiftDev007/NightPrint/tree/v1.0.1) 和 [v1.0.0 源码](https://github.com/NightShiftDev007/NightPrint/tree/v1.0.0)。下载不同版本时请分开保存各自的 `SHA256SUMS.txt`。

## NightPrint 1.0.7

[v1.0.7 正式发布](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.7) · [启动与关闭](docs/settings.md#启动与关闭)

- 修复 Windows 登录后自动启动时，主窗口可能一片漆黑、需要退出重开的问题。启用「登录后启动到托盘」后，程序直接驻留托盘，首次打开时才显示主窗口。
- 自动启动时主窗口采用软件渲染，减少显卡驱动初始化期间的显示异常。手动启动沿用原有渲染方式。
- 未指定打印机时，在后台查询系统默认打印机，避免网络打印机响应慢时阻塞界面。

## NightPrint 1.0.6

[v1.0.6 正式发布](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.6) · [启动与关闭](docs/settings.md#启动与关闭)

- 修复主窗口隐藏后，托盘右键菜单可能一直停留在屏幕上的问题。点击菜单外、切换窗口或按 Esc 即可收起菜单，无需退出 NightPrint。
- 收起菜单时，当前队列和文件夹监视继续保留。左键点击托盘图标仍可恢复主窗口。

## NightPrint 1.0.5

[v1.0.5 正式发布](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.5) · [启动与关闭](docs/settings.md#启动与关闭) · [保存打印任务](docs/README.md#保留当前队列)

- 移除队列自动保存与启动恢复提示。退出前可按 `Ctrl+S` 手动保存任务，打印历史和工具箱续打计划仍保留。
- 程序运行期间常驻 Windows 系统托盘，显示或恢复主窗口后图标仍保留。左键打开窗口，右键可退出。
- 主窗口默认每次询问关闭方式，可选「取消」「退出程序」或「最小化到托盘」。旧版直接退出的设置会重置为「每次询问」，需要直接退出时可在「启动与关闭」重新选择。
- 升级前请先手动保存需要继续处理的队列。旧版自动快照保留在原目录，新版不再读取、写入或迁移这些快照。

## NightPrint 1.0.4

[v1.0.4 正式发布](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.4) · [安装与升级](docs/README.md#安装与升级)

- 应用名称统一为 NightPrint，更新窗口、设置向导、托盘、右键菜单、安装程序和快捷方式。
- 保留原有安装标识与数据目录。升级时沿用原安装目录即可继续使用本地设置、模板和历史。

## NightPrint 1.0.3

[v1.0.3 正式发布](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.3) · [文件夹监视与托盘选表](docs/settings.md#文件夹监视) · [打印检查](prototypes/Argus/README.md#检查与输出)

- NightPrint 使用独立的月牙、星光与打印机图标。主窗口、托盘、文件夹监视提示和安装程序采用同一套图形，小尺寸图标单独简化。
- 修正批量打印将原稿贴边一律提示为「贴边或超界」的问题。适配模式按驱动的可打印区域排版，原尺寸与自定义比例保留裁切风险提醒。原稿 5 mm 参考带可在「版面体检」里查看。
- 打印检查分开显示已检查文件数、提醒和错误。只有提醒时可以继续核对。
- 文件夹监视在系统托盘旁显示文件、规则和打印机。单个或多个普通文件、单工作表文件默认在 3 秒后打印。操作提示后本批倒计时停止，不会自行恢复。
- 多文件共用一个提示，支持逐个勾选、整批全选和按工作簿选表。点击「在主窗口打开」将仍在等待的文件和选择带入原队列，不自动提交。
- 托盘文件列表改为单行显示，工作表横向排列。整批共用顶部选择的打印机，监视规则名称移至文件名悬停提示。
- 托盘提示显示每个文件的打印页数和勾选总页数，切换工作表后自动重新计算。带入主窗口时复用已排版的文档。
- 多工作表文件等待勾选并确认，只打印所选工作表。取消或关闭提示不会提交任务或移动源文件。

## NightPrint 1.0.2

[v1.0.2 正式发布](https://github.com/NightShiftDev007/NightPrint/releases/tag/v1.0.2) · [设置变化图解](docs/settings.md)

- 首次配置和「数据与历史」共用一个保存位置，自动分类存放数据、历史、PDF 输出、配置、日志和缓存。更换位置时仅复制缺失的数据、历史与引擎配置，目标同名文件优先。原目录和已有 PDF 保留。
- 可查看打印历史与用量占用，按时间和空间限制清理旧记录。两项默认不限。关闭自动保存队列可停止更新快照和提示恢复。
- 设置改用分类导航，支持搜索、偏好 JSON 导入导出、登录后启动到托盘、窗口置顶、界面动画、打印状态提醒和 F1 快捷键帮助。
- AI 访问页展示访问状态，增加复制指令、配置和命令入口。偏好导入不会覆盖本机授权。

## NightPrint 1.0.1

- 新增首次配置向导，可选择 Windows 打印入口、登录启动、当次管理员权限、应用数据、打印历史及 PDF 目录。
- 正式版直接使用本机队列，移除演示切换及默认示例文件。
- 可选本机只读 MCP，默认关闭，提供队列、历史和用量统计。

## NightPrint 1.0.0

基于 PrintPile 1.2.2 二次开发，界面设计灵感来自 Argus。首个独立版本加入 WPF 桌面工作区、打印工具箱、整套与跨文件拼版、页面编辑、离线 OCR、PDF 导出、任务恢复、设备分配和 Windows 右键菜单。

---

# 上游 PrintPile 历史记录

下方保留上游原版更新记录。历史版本号、Win7 支持及更新服务仅适用于上游项目。NightPrint 当前安装包面向 Windows 10 / 11 x64。

## 主线（Windows 10 / 11）

### 1.2.2 — 2026-11-14

- 新增「虚拟打印机保存位置」：打印到 Microsoft Print to PDF 时可选保存目录，支持"打印前询问"与"每次不询问"
- 修复加密 PDF 密码引导失效（pdfium 错误码映射错位）、WebP 图片无法识别等 13 处缺陷
- 页码范围填写无效时不再回退为打印全部页，改为单文件记失败并继续
- 更新包下载支持 SHA-256 校验（清单条目带 `sha256` 字段即校验）
- 全应用输入框统一样式（极光渐变描边，聚焦高亮）；主列表份数/页码范围改为可见输入框
- PNG 图片可直接双击预览（不再要求转 PDF）；预览参数条单行布局
- 历史页悬停显示完整路径与详情，双击路径一键复制；列头更名「原文件所在路径」
- 批量转换提速（不再等待用户自己打开的 Office 进程）；settings.json 原子写；30+ 项稳定性修复

### 1.2.1 — 2026-10-17

- 设置页新增「开机自启动」开关（默认关闭，HKCU Run 值名 `PrintPile`）
- 安装/升级保留全部数据

### 1.2.0 — 2026-10-15

- 全面免费：移除激活、试用期、功能门控与数量限制
- 许可证改为 GNU GPLv3
- 全功能对所有用户开放

### 1.1.0 — 2026-10-13

- 新增「监视文件夹」：目录内新文件按规则自动加入打印队列
- 规则支持时段、格式、子目录、套用模板

### 1.0.0 — 2026-10-11

- 首个正式版（历史版本，商业授权模式已终止）

## Win7 精简版

### 1.3.1 — 2026-11-14

- 回植主线修复：PDF 密码引导（pdfium 错误码）、WebP 识别、WPS 引擎判定与转换提速
- 删除无调用死代码（PrinterDevMode 等），随包组件与 1.3.0 布局一致
- 本版为本地构建，UI 门禁在 Win7 终验机复验中

### 1.3.0 — 2026-10-25

- 新增「监视文件夹」自动打印（与主线同款规则引擎）
- 界面结构对齐主线：打印任务 / 历史 / 设置 / 关于

### 1.2.1 — 2026-10-24

- 新增内置检查更新：每日一查、立即检查、一键升级
- 官网提供独立更新清单 `manifest-win7.json`

### 1.2.0 — 2026-10-16

- 首个 Win7 精简版：免 UAC 安装包＋便携 zip
- 无需 VC++ 运行库或系统补丁（运行库随包）
