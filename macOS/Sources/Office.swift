import Foundation
import PDFKit

enum Office {
    static let extensions: Set<String> = ["doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "ods", "odp"]
    #if NIGHTPRINT_QA
    static var isolatedApplications: URL?
    #endif

    static func binary(in app: URL) -> URL { app.appendingPathComponent("Contents/MacOS/soffice") }
    static var executable: URL {
        let personal = binary(in: OfficeInstaller.destination)
        #if NIGHTPRINT_QA
        if isolatedApplications != nil { return personal }
        #endif
        let system = binary(in: URL(fileURLWithPath: "/Applications/LibreOffice.app"))
        return FileManager.default.isExecutableFile(atPath: system.path) ? system : personal
    }
    static var available: Bool { FileManager.default.isExecutableFile(atPath: executable.path) }


    static let spreadsheets: Set<String> = ["xls", "xlsx", "ods"]

    struct Workbook {
        let names: [String]
        let chosen: [String]
    }

    // 只读取工作簿目录，不解压原始工作表、外部链接或宏。修改仅在隔离副本中执行。
    static func select(_ selection: [String]?, in copy: URL) throws -> Workbook {
        let root = copy.deletingLastPathComponent()
        let part = "xl/workbook.xml"
        let pipe = Pipe()
        let unzip = Process()
        unzip.executableURL = URL(fileURLWithPath: "/usr/bin/unzip")
        unzip.arguments = ["-p", copy.path, part]
        unzip.standardInput = FileHandle.nullDevice
        unzip.standardOutput = pipe
        unzip.standardError = FileHandle.nullDevice
        try unzip.run()
        var xml = Data()
        while let chunk = try pipe.fileHandleForReading.read(upToCount: 65536), !chunk.isEmpty {
            xml.append(chunk)
            if xml.count > 8_388_608 {
                try? pipe.fileHandleForReading.close()
                if unzip.isRunning { unzip.terminate() }
                throw PrintIssue("工作簿目录过大，请先在表格应用中导出 PDF。")
            }
        }
        unzip.waitUntilExit()
        guard unzip.terminationStatus == 0, !xml.isEmpty else { throw PrintIssue("无法读取工作表，请检查文件是否加密。") }
        let book = try XMLDocument(data: xml, options: [.nodeLoadExternalEntitiesNever, .nodePreserveAll])
        let nodes = try book.nodes(forXPath: "/*[local-name()='workbook']/*[local-name()='sheets']/*[local-name()='sheet']").compactMap { $0 as? XMLElement }
        var visible = [(Int, XMLElement, String)]()
        for (index, node) in nodes.enumerated() {
            let state = node.attribute(forName: "state")?.stringValue ?? "visible"
            if state == "visible", let name = node.attribute(forName: "name")?.stringValue { visible.append((index, node, name)) }
        }
        let names = visible.map { $0.2 }
        let requested = Set(selection ?? names)
        let chosen = names.filter(requested.contains)
        guard !chosen.isEmpty, chosen.count == requested.count, Set(names).count == names.count else {
            throw PrintIssue("所选工作表已不存在、已隐藏或未选择，请重新添加文件。")
        }
        if chosen.count != names.count {
            func set(_ node: XMLElement, _ key: String, _ value: String) {
                node.removeAttribute(forName: key)
                node.addAttribute(XMLNode.attribute(withName: key, stringValue: value) as! XMLNode)
            }
            for (_, node, name) in visible where !requested.contains(name) { set(node, "state", "hidden") }
            let first = visible.first { requested.contains($0.2) }!.0
            for case let view as XMLElement in try book.nodes(forXPath: "//*[local-name()='workbookView']") {
                set(view, "activeTab", String(first))
                set(view, "firstSheet", String(first))
            }
            let target = root.appendingPathComponent(part)
            try FileManager.default.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true)
            try book.xmlData().write(to: target, options: .atomic)
            try process("/usr/bin/zip", args: ["-q", copy.path, part], root: root)
        }
        return Workbook(names: names, chosen: chosen)
    }

    static func process(_ path: String, args: [String], root: URL) throws {
        let worker = Process()
        worker.executableURL = URL(fileURLWithPath: path)
        worker.arguments = args
        worker.currentDirectoryURL = root
        worker.standardOutput = FileHandle.nullDevice
        worker.standardError = FileHandle.nullDevice
        worker.standardInput = FileHandle.nullDevice
        let completion = DispatchSemaphore(value: 0)
        worker.terminationHandler = { _ in completion.signal() }
        try worker.run()
        if completion.wait(timeout: .now() + 90) == .timedOut {
            if worker.isRunning { worker.terminate() }
            throw PrintIssue("本地 Office 转换超时，请先导出为 PDF。")
        }
        guard worker.terminationStatus == 0 else { throw PrintIssue("工作簿处理失败，原件已保留。") }
    }

    static func convert(_ url: URL, selection: [String]? = nil) throws -> (PDFDocument, Workbook?) {
        let fm = FileManager.default
        guard available else {
            throw PrintIssue("缺少 LibreOffice，可从 NightPrint 设置中安装。")
        }
        let root = fm.temporaryDirectory.appendingPathComponent("NightPrint-\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: root, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        defer { try? fm.removeItem(at: root) }
        let profile = root.appendingPathComponent("profile", isDirectory: true)
        let ext = url.pathExtension.lowercased()
        var copy = root.appendingPathComponent("input").appendingPathExtension(ext)
        try fm.copyItem(at: url, to: copy)
        func convertTo(_ format: String) throws -> URL {
            try process(executable.path, args: ["-env:UserInstallation=\(profile.absoluteString)", "--headless", "--norestore",
                                                "--convert-to", format, "--outdir", root.path, copy.path], root: root)
            let output = root.appendingPathComponent("input." + format)
            guard fm.fileExists(atPath: output.path) else { throw PrintIssue("转换失败，请检查源文件格式或加密状态。") }
            return output
        }
        var workbook: Workbook?
        if spreadsheets.contains(ext) {
            if ext != "xlsx" { copy = try convertTo("xlsx") }
            workbook = try select(selection, in: copy)
        }
        let bytes = try Data(contentsOf: convertTo("pdf"))
        guard let pdf = PDFDocument(data: bytes), pdf.pageCount > 0 else { throw PrintIssue("所选内容没有可打印的页面。") }
        return (pdf, workbook)
    }
}
