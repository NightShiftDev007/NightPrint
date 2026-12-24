import Foundation
import PDFKit

enum Office {
    static let extensions: Set<String> = ["doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "ods", "odp"]
    static let executable = URL(fileURLWithPath: "/Applications/LibreOffice.app/Contents/MacOS/soffice")

    // 只使用本机安装的 LibreOffice。每次转换都使用独立配置与输出目录。
    static func convert(_ url: URL) throws -> PDFDocument {
        let fm = FileManager.default
        guard fm.isExecutableFile(atPath: executable.path) else {
            throw PrintIssue("请将 LibreOffice 安装到「应用程序」，或用原应用将文档导出为 PDF 后再添加。")
        }
        let root = fm.temporaryDirectory.appendingPathComponent("NightPrint-\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: root, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        defer { try? fm.removeItem(at: root) }
        let profile = root.appendingPathComponent("profile", isDirectory: true)
        let copy = root.appendingPathComponent("input").appendingPathExtension(url.pathExtension)
        try fm.copyItem(at: url, to: copy)
        let worker = Process()
        worker.executableURL = executable
        worker.arguments = ["-env:UserInstallation=\(profile.absoluteString)", "--headless", "--norestore", "--convert-to", "pdf",
                            "--outdir", root.path, copy.path]
        worker.standardOutput = FileHandle.nullDevice
        worker.standardError = FileHandle.nullDevice
        let completion = DispatchSemaphore(value: 0)
        worker.terminationHandler = { _ in completion.signal() }
        try worker.run()
        if completion.wait(timeout: .now() + 90) == .timedOut {
            if worker.isRunning { worker.terminate() }
            throw PrintIssue("本地 Office 转换超时，请先导出为 PDF。")
        }
        guard worker.terminationStatus == 0,
              let bytes = try? Data(contentsOf: root.appendingPathComponent("input.pdf")),
              let pdf = PDFDocument(data: bytes), pdf.pageCount > 0 else {
            throw PrintIssue("转换失败，请检查文档是否加密或先导出为 PDF。")
        }
        return pdf
    }
}
