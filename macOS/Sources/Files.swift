import AppKit
import CoreText
import PDFKit
import UniformTypeIdentifiers

let printableExtensions: Set<String> = ["pdf", "jpg", "jpeg", "png", "heic", "txt", "rtf"]

func printSource(_ url: URL) -> Bool {
    guard printableExtensions.contains(url.pathExtension.lowercased()),
          !url.lastPathComponent.hasPrefix("~"),
          let values = try? url.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey]) else { return false }
    return values.isRegularFile == true && values.isSymbolicLink != true
}

func expandFolders(_ urls: [URL]) -> [URL] {
    urls.flatMap { url -> [URL] in
        guard url.isFileURL, (try? url.resourceValues(forKeys: [.isDirectoryKey]))?.isDirectory == true,
              let children = FileManager.default.enumerator(at: url, includingPropertiesForKeys: [.isRegularFileKey, .isSymbolicLinkKey],
                                                          options: [.skipsHiddenFiles, .skipsPackageDescendants])
        else { return [url] }
        return children.compactMap { $0 as? URL }.filter { printSource($0) || isOfficeSource($0) }
            .sorted { $0.path.localizedStandardCompare($1.path) == .orderedAscending }
    }
}

func isOfficeSource(_ url: URL) -> Bool {
    guard Office.extensions.contains(url.pathExtension.lowercased()), !url.lastPathComponent.hasPrefix("~"),
          let values = try? url.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey]) else { return false }
    return values.isRegularFile == true && values.isSymbolicLink != true
}

func textDocument(_ url: URL) throws -> PDFDocument {
    let content: NSAttributedString
    if url.pathExtension.lowercased() == "rtf" {
        content = try NSAttributedString(url: url, options: [.documentType: NSAttributedString.DocumentType.rtf], documentAttributes: nil)
    } else {
        content = NSAttributedString(string: try String(contentsOf: url, encoding: .utf8),
                                     attributes: [.font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor.black])
    }
    let failed = PrintIssue("文本为空或无法排版。")
    guard content.length > 0 else { throw failed }
    let framesetter = CTFramesetterCreateWithAttributedString(content)
    var rect = CGRect(x: 0, y: 0, width: 595, height: 842)
    let path = CGPath(rect: rect.insetBy(dx: 42, dy: 42), transform: nil)
    let data = NSMutableData()
    guard let sink = CGDataConsumer(data: data), let ctx = CGContext(consumer: sink, mediaBox: &rect, nil) else { throw failed }
    var index = 0
    while index < content.length {
        let frame = CTFramesetterCreateFrame(framesetter, CFRange(location: index, length: 0), path, nil)
        let length = CTFrameGetVisibleStringRange(frame).length
        guard length > 0 else { throw failed }
        ctx.beginPDFPage(nil)
        ctx.textMatrix = .identity
        CTFrameDraw(frame, ctx)
        ctx.endPDFPage()
        index += length
    }
    ctx.closePDF()
    guard let result = PDFDocument(data: data as Data) else { throw failed }
    return result
}

struct TaskFile: Codable {
    struct Item: Codable {
        let path: String
        let range: String
        let copies: Int
        let included: Bool
        let rotation: Int?
        let sheets: [String]?
    }
    let version: Int
    let layout: String
    let items: [Item]

    static func save(_ files: [QueueFile], layout: LayoutMode) throws {
        let panel = NSSavePanel()
        panel.directoryURL = LocalData.root.appendingPathComponent("data")
        panel.allowedContentTypes = [.json]
        panel.nameFieldStringValue = "NightPrint.queue.json"
        panel.message = "只保存本机文件路径、份数、选页和排版，请保留原件。"
        guard panel.runModal() == .OK, let url = panel.url else { return }
        try JSONEncoder().encode(capture(files, layout: layout)).write(to: url, options: .atomic)
    }

    static func capture(_ files: [QueueFile], layout: LayoutMode) -> TaskFile {
        TaskFile(version: 1, layout: layout.rawValue, items: files.map {
            Item(path: $0.url.path, range: $0.range, copies: $0.copies, included: $0.included, rotation: $0.rotation, sheets: $0.workbook?.chosen)
        })
    }

    static func choose() -> URL? {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.json]
        panel.message = "打开后将读取记录中的文件并替换当前队列。请先保存当前队列，仅打开可信任务。"
        return panel.runModal() == .OK ? panel.url : nil
    }

    static func open(_ url: URL) async throws -> ([QueueFile], LayoutMode) {
        let task = try JSONDecoder().decode(TaskFile.self, from: Data(contentsOf: url))
        return try await restore(task)
    }

    static func restore(_ task: TaskFile) async throws -> ([QueueFile], LayoutMode) {
        guard task.version == 1, let mode = LayoutMode(rawValue: task.layout), !task.items.isEmpty else {
            throw PrintIssue("不支持的队列格式。")
        }
        var files = [QueueFile]()
        for item in task.items {
            let path = URL(fileURLWithPath: item.path)
            guard item.path.hasPrefix("/"), printSource(path) || isOfficeSource(path), (1...99).contains(item.copies) else {
                throw PrintIssue("文件缺失或参数有误，已保留原队列。\n\(item.path)")
            }
            if isOfficeSource(path) && !Office.available {
                guard await OfficeSetup.shared.ensure() else { throw CancellationError() }
            }
            var file = try await QueueFile.read(path, sheets: item.sheets)
            file.range = item.range
            file.copies = item.copies
            file.included = item.included
            if let rotation = item.rotation, [0, 90, 180, 270].contains(rotation) { file.rotation = rotation }
            files.append(file)
        }
        return (files, mode)
    }
}
