import AppKit
import PDFKit

@main
struct Check {
    static func check(_ condition: @autoclosure () throws -> Bool, _ text: String) throws {
        guard try condition() else { throw PrintIssue(text) }
        print("PASS \(text)")
    }

    static func reject(_ text: String, _ action: () throws -> Void) throws {
        do { try action() } catch is PrintIssue { print("PASS \(text)"); return }
        throw PrintIssue("Expected rejection: \(text)")
    }

    static func main() throws {
        _ = NSApplication.shared
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: dir) }
        let original = PDFDocument()
        for i in 1...4 {
            let page = PDFPage()
            page.setBounds(CGRect(x: 0, y: 0, width: 300 + i, height: 500), for: .mediaBox)
            original.insert(page, at: original.pageCount)
        }
        let url = dir.appendingPathComponent("原件.pdf")
        try check(original.write(to: url), "fixture")
        let image = dir.appendingPathComponent("图片.png")
        try FileManager.default.copyItem(at: URL(fileURLWithPath: CommandLine.arguments[1]), to: image)
        var first = try QueueFile(url)
        let photo = try QueueFile(image)
        var skipped = first
        skipped.range = "0"
        skipped.included = false
        first.range = "4, 1-2，2"
        first.copies = 2
        let batch = try PrintBatch([photo, skipped, first])
        let merged = try batch.compose()
        try check(batch.pageCount == 7 && merged.pageCount == 7, "images, selection and copies")
        let out = dir.appendingPathComponent("合并.pdf")
        try exportPDF(merged, to: out, sources: [url, image])
        let result = try QueueFile(out)
        let widths = (1..<7).map { Int(result.source.page(at: $0)!.bounds(for: .mediaBox).width) }
        try check(widths == [304, 301, 302, 304, 301, 302], "page order after export")
        try check(first.source.pageCount == 4, "source preserved")
        var rotated = first
        rotated.rotation = 90
        let rotatedDocument = try PrintBatch([rotated]).compose()
        try check(rotatedDocument.page(at: 0)?.rotation == 90 && first.source.page(at: 3)?.rotation == 0, "non-destructive rotation")
        try check(QueueFile.pages("", count: 2) == [0, 1], "all pages")
        for bad in ["0", "1-5", "2-1", "-1", "1,,2", "1-", "1.2"] {
            try reject(bad) { _ = try QueueFile.pages(bad, count: 4) }
        }
        try reject("empty queue") { _ = try PrintBatch([skipped]) }
        try reject("source overwrite") { try exportPDF(merged, to: url, sources: [url]) }
        try reject("unsupported file") { _ = try QueueFile(dir.appendingPathComponent("unknown.exe")) }
        try reject("batch limit") { _ = try PrintBatch(Array(repeating: first, count: 400)) }
        try check(try printOperation(for: merged).showsPrintPanel, "printer dialog required, no job submitted")
        try check(try LayoutMode.two.render(merged).pageCount == 4, "2-up")
        try check(try LayoutMode.four.render(merged).pageCount == 2, "4-up")
        try check(try LayoutMode.fit.render(merged).pageCount == 7, "A4")
        let watch = FolderWatch()
        watch.start(dir)
        let txt = dir.appendingPathComponent("文本.txt")
        try String(repeating: "NightPrint 批量打印\n", count: 250).write(to: txt, atomically: true, encoding: .utf8)
        watch.scan()
        try check(watch.pending.isEmpty, "watcher waits for stable file")
        watch.scan()
        try check(watch.pending.map(\.lastPathComponent) == [txt.lastPathComponent], "watcher ignores preexisting files")
        watch.clear()
        watch.scan()
        try check(watch.pending.isEmpty, "watcher does not resubmit ignored files")
        watch.stop()
        try check(try QueueFile(txt).source.pageCount > 1, "plain text pagination")
        try check(expandFolders([dir]).count == 4, "folder import")
        let textDocument = try QueueFile(txt).source
        let textPage = textDocument.page(at: 0)!
        let bitmap = textPage.thumbnail(of: CGSize(width: 1200, height: 1700), for: .cropBox)
        guard let pixels = bitmap.cgImage(forProposedRect: nil, context: nil, hints: nil) else { throw PrintIssue("OCR fixture failed") }
        let lines = try OfflineOCR.recognize(pixels)
        try check(lines.contains { $0.text.lowercased().contains("nightprint") }, "Vision offline OCR")
        let scan = PDFPage(image: bitmap)!
        let searchable = try OfflineOCR.searchablePage(scan, lines: lines)
        let ocr = PDFDocument()
        ocr.insert(searchable, at: 0)
        let ocrURL = dir.appendingPathComponent("ocr.pdf")
        try exportPDF(ocr, to: ocrURL, sources: [txt, url])
        let exportedText = PDFDocument(url: ocrURL)?.string ?? ""
        try check(exportedText.lowercased().contains("nightprint"), "searchable OCR layer, read back: \(exportedText.prefix(100))")
    }
}
