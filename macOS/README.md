# NightPrint for macOS · 开发预览

本分支用于验证 macOS 13 及以上版本的 Apple 芯片和 Intel Mac。Windows 正式版仍从 [Releases](https://github.com/NightShiftDev007/NightPrint/releases) 下载。

在 [macOS 构建记录](https://github.com/NightShiftDev007/NightPrint/actions/workflows/macos-preview.yml?query=branch%3Amacos-preview) 选择成功的构建，登录 GitHub 后在 Artifacts 下载 NightPrint-macOS-Universal-Preview。解压后运行 `shasum -a 256 -c SHA256SUMS.txt`，打开 DMG，将 NightPrint 拖到「应用程序」。预览版只有本地临时签名，未经 Apple 公证，系统可能阻止运行。开发者也可以在已安装 Xcode 命令行工具的 Mac 上从仓库根目录运行 `bash macOS/build.sh` 本机构建。

## 使用

拖入 PDF、PNG、JPEG 或 HEIC，或按 ⌘O 选取文件。左侧勾选文件，用上下箭头排序。页码留空代表全部，输入 `4,1-2` 会先打印第 4 页，再打印第 1、2 页。重复页码只保留一次。按文件设置份数，每批最多 2000 页。右侧为原件，点击「整批预览」核对输出顺序和重复份数。⌘S 导出 PDF，⌘P 打开系统打印面板，整批共用一台打印机。文件份数已计入合并结果，系统份数表示整批重复次数。

预览版暂不导入加密 PDF。合并会创建新的 PDF，交互表单、链接和数字签名不保证保留。请保留原件。测试会检查选页、份数、混排、导出与打印面板，不会向设备提交任务。

NightPrint 基于 [PrintPile](https://github.com/xmmtr/printpile) 二次开发，界面设计灵感来自 Argus。macOS 端使用 SwiftUI、AppKit 和 PDFKit，沿用仓库的 GPLv3 许可。
