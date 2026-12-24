# NightPrint for macOS · 开发预览

本分支用于验证 macOS 13 及以上版本的 Apple 芯片和 Intel Mac。Windows 正式版仍从 [Releases](https://github.com/NightShiftDev007/NightPrint/releases) 下载。

在 [macOS 构建记录](https://github.com/NightShiftDev007/NightPrint/actions/workflows/macos-preview.yml?query=branch%3Amacos-preview) 选择成功的构建，登录 GitHub 后在 Artifacts 下载 NightPrint-macOS-Universal-Preview。解压后运行 `shasum -a 256 -c SHA256SUMS.txt`，打开 DMG，将 NightPrint 拖到「应用程序」。预览版只有本地临时签名，未经 Apple 公证，系统可能阻止运行。开发者也可以在已安装 Xcode 命令行工具的 Mac 上从仓库根目录运行 `bash macOS/build.sh` 本机构建。

## 第一批文件

拖入 PDF、PNG、JPEG 或 HEIC，或按 ⌘O 选取文件。左侧勾选文件，用上下箭头排序。页码留空代表全部，输入 `4,1-2` 会先打印第 4 页，再打印第 1、2 页。重复页码只保留一次。按文件设置份数，每批最多 2000 页。右侧为原件，点击「整批预览」核对输出顺序和重复份数。⌘S 导出 PDF，⌘P 打开系统打印面板，整批共用一台打印机。文件份数已计入合并结果，系统份数表示整批重复次数。

### 常用操作

| 想做什么 | 操作 |
| --- | --- |
| 添加文件夹 | 队列右上角「… → 添加文件夹」，包含子目录，跳过隐藏文件、目录链接和临时文件 |
| 调整顺序 | 按行上移或下移，或在「…」中按文件名排序、倒序排列。搜索只影响显示，隐藏的勾选项仍会打印 |
| 选页与旋转 | 文件行右侧菜单可选奇数页、偶数页、倒序打印选页、顺时针旋转或在访达中显示。旋转作用于输出，右侧原件保持不变 |
| 打印模板 | 选择「打印模板」，保存常用的排版及份数。应用模板会更新整批排版和当前勾选文件的份数，保留选页 |
| 保存任务 | 选择「… → 保存队列」，把路径、选页、份数和排版保存到 JSON。只打开可信任务，注意保护其中的文件路径。此格式与 Windows 的任务文件不互通 |
| 排版 | 底部可选原始页面、适配 A4、A4 每面 2 页或 4 页。拼版按整批顺序连续填充，系统打印面板请保留每张 1 页，避免重复拼版 |
| 扫描件和图片 | 选择文件，点击「离线 OCR」。可复制简体中文和英文识别结果，或导出带文字层的 PDF。一次处理一份原件的全部页面，已有文字的页面不叠加 OCR。要继续合并可将识别结果重新添加到队列 |
| 打印历史 | 保存最近 200 次系统接受的打印操作，记录时间、首个文件名、文件数及输出页数。可清空记录或在齿轮菜单关闭记录。取消打印不会记入，记录不代表实体设备成功出纸 |
| 监视文件夹 | 选择「文件夹监视 → 选择监视文件夹」。只处理当前目录新增的 PDF、图片、TXT 和 RTF。文件大小和修改时间连续两次一致后合并提示，勾选后加入队列，忽略不会移动或删除原件 |
| 后台运行 | 点击「收起到菜单栏」保留队列。通过菜单栏图标恢复窗口、查看新文件、停止监视或退出。退出前请手动保存需要保留的队列 |

### 格式和平台差异

- 支持 UTF-8 TXT 和 RTF。需要 Word、Excel、PowerPoint 或 OpenDocument 时，请先安装 [LibreOffice](https://www.libreoffice.org/download/download-libreoffice/) 到 `/Applications/LibreOffice.app`。NightPrint 在本机临时目录中[转换为 PDF](https://help.libreoffice.org/latest/en-US/text/shared/guide/start_parameters.html)，不修改原件。仅导入可信文档。字体、分页和受支持格式取决于 LibreOffice。表格按转换后的页码选择，暂不按工作表选择。不能转换时请先在源应用中导出 PDF。
- 预览版暂不导入加密 PDF。合并或重新排版会创建新 PDF，交互表单、链接和数字签名不保证保留。请保留原件。
- 通过 [PDFKit](https://developer.apple.com/documentation/pdfkit/pdfdocument/printoperation%28for%3Ascalingmode%3Aautorotate%3A%29) 调用系统打印面板，单双面、颜色、纸张等取决于打印机驱动。监视只在本次运行期间生效，一次一个文件夹。不会自动提交打印，需在系统面板确认。
- 暂未移植 Windows 资源管理器集成、WPS/Office 自动化、AI 接口、完整工具箱及数据迁移。Windows 正式版和 macOS 预览版分别维护。

### 构建验证

构建脚本会检查文件夹监视、选页、份数、合并、拼版、文字层、原件保护和系统打印面板，并验证 [两种架构](https://developer.apple.com/documentation/apple-silicon/building-a-universal-macos-binary) 和磁盘镜像。GitHub Actions 还会挂载 DMG 并试启动应用。自动测试不会向设备提交打印任务。

NightPrint 基于 [PrintPile](https://github.com/xmmtr/printpile) 二次开发，界面设计灵感来自 Argus。macOS 端使用 SwiftUI、AppKit 和 PDFKit，沿用仓库的 GPLv3 许可。
