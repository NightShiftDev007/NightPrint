import AppKit
import PDFKit

struct PrintIssue: LocalizedError {
    let reason: String
    init(_ reason: String) { self.reason = reason }
    var errorDescription: String? { reason }
}

struct QueueFile: Identifiable {
    let id = UUID()
    let url: URL
    var source: PDFDocument
    var workbook: Office.Workbook?
    var included = true
    var range = ""
    var copies = 1
    var rotation = 0
    var name: String { url.lastPathComponent }

    static func read(_ url: URL, sheets: [String]? = nil) async throws -> QueueFile {
        if isOfficeSource(url) {
            return try await Task.detached(priority: .userInitiated) { try QueueFile(url, sheets: sheets) }.value
        }
        return try QueueFile(url)
    }

    init(_ url: URL, sheets: [String]? = nil) throws {
        self.url = url
        guard url.isFileURL else { throw PrintIssue("请添加本地文件。") }
        switch url.pathExtension.lowercased() {
        case "pdf":
            guard let pdf = PDFDocument(url: url), pdf.pageCount > 0, !pdf.isEncrypted else {
                throw PrintIssue("无法读取 PDF，请检查文件是否损坏或加密。")
            }
            source = pdf
        case "txt", "rtf":
            source = try textDocument(url)
        case "png", "jpg", "jpeg", "heic":
            guard let image = NSImage(contentsOf: url), let page = PDFPage(image: image) else {
                throw PrintIssue("无法读取图片。")
            }
            source = PDFDocument()
            source.insert(page, at: 0)
        default:
            if isOfficeSource(url) {
                let converted = try Office.convert(url, selection: sheets)
                source = converted.0
                workbook = converted.1
                return
            }
            throw PrintIssue("支持 PDF、图片、TXT、RTF。其他文档请先导出为 PDF。")
        }
    }

    static func compactRange(_ pages: [Int]) -> String {
        var parts = [String]()
        var i = 0
        while i < pages.count {
            let first = pages[i] + 1
            while i + 1 < pages.count && pages[i + 1] == pages[i] + 1 { i += 1 }
            let last = pages[i] + 1
            parts.append(first == last ? String(first) : "\(first)-\(last)")
            i += 1
        }
        return parts.joined(separator: ",")
    }

    // 保留用户指定的顺序，重叠页码只打印一次。重复整份请使用份数。
    static func pages(_ input: String, count: Int) throws -> [Int] {
        let text = input.trimmingCharacters(in: .whitespacesAndNewlines)
        guard count > 0 else { throw PrintIssue("文件没有可打印的页面。") }
        if text.isEmpty { return Array(0..<count) }
        let error = PrintIssue("请输入 1 到 \(count) 的页码，例如 1,3-5。")
        var result = [Int]()
        var seen = Set<Int>()
        for part in text.replacingOccurrences(of: "，", with: ",").split(separator: ",", omittingEmptySubsequences: false) {
            let bounds = part.split(separator: "-", omittingEmptySubsequences: false)
                .map { Int($0.trimmingCharacters(in: .whitespaces)) }
            guard (1...2).contains(bounds.count), let first = bounds[0], let last = bounds[bounds.count - 1],
                  first > 0, last >= first, last <= count else { throw error }
            for page in first...last where seen.insert(page).inserted { result.append(page - 1) }
        }
        return result
    }
}

struct PrintBatch {
    struct Entry {
        let file: QueueFile
        let pages: [Int]
    }
    let entries: [Entry]
    let pageCount: Int

    init(_ files: [QueueFile]) throws {
        var selected = [Entry]()
        var total = 0
        for file in files where file.included {
            do {
                let pages = try QueueFile.pages(file.range, count: file.source.pageCount)
                guard (1...99).contains(file.copies), pages.count <= (2000 - total) / file.copies else {
                    throw PrintIssue("每份文件最多 99 份，每批最多 2000 页，请分批处理。")
                }
                total += pages.count * file.copies
                selected.append(Entry(file: file, pages: pages))
            } catch { throw PrintIssue("\(file.name) · \(error.localizedDescription)") }
        }
        guard !selected.isEmpty else { throw PrintIssue("请先勾选需要打印的文件。") }
        entries = selected
        pageCount = total
    }

    func compose() throws -> PDFDocument {
        let output = PDFDocument()
        for entry in entries {
            for _ in 0..<entry.file.copies {
                for index in entry.pages {
                    guard let page = entry.file.source.page(at: index)?.copy() as? PDFPage else {
                        throw PrintIssue("无法读取 \(entry.file.name) 第 \(index + 1) 页。")
                    }
                    if entry.file.rotation != 0 {
                        page.rotation = (page.rotation + entry.file.rotation) % 360
                    }
                    output.insert(page, at: output.pageCount)
                }
            }
        }
        guard output.pageCount == pageCount else { throw PrintIssue("合并后的页数与队列不符。") }
        return output
    }
}

func exportPDF(_ document: PDFDocument, to target: URL, sources: [URL]) throws {
    let destination = target.resolvingSymlinksInPath().standardizedFileURL
    guard !sources.contains(where: {
        $0.resolvingSymlinksInPath().standardizedFileURL.path.caseInsensitiveCompare(destination.path) == .orderedSame
    }) else { throw PrintIssue("不能覆盖队列中的原件，请另存为其他文件名。") }
    guard let data = document.dataRepresentation(), PDFDocument(data: data)?.pageCount == document.pageCount else {
        throw PrintIssue("无法生成完整的 PDF。")
    }
    try data.write(to: target, options: .atomic)
}

func printOperation(for document: PDFDocument, actualSize: Bool = false) throws -> NSPrintOperation {
    guard let info = NSPrintInfo.shared.copy() as? NSPrintInfo else { throw PrintIssue("无法获取打印设置。") }
    if actualSize {
        info.orientation = .portrait
        info.paperSize = CardPrint.paper.size
        info.scalingFactor = 1
    }
    guard let job = document.printOperation(for: info, scalingMode: actualSize ? .pageScaleNone : .pageScaleToFit, autoRotate: !actualSize) else {
        throw PrintIssue("无法启动系统打印，请检查打印机设置。")
    }
    job.jobTitle = "NightPrint"
    job.showsPrintPanel = true
    job.showsProgressPanel = true
    return job
}
