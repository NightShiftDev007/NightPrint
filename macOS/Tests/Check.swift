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

    @MainActor static func main() throws {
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
        let incoming = dir.appendingPathComponent("incoming")
        try FileManager.default.createDirectory(at: incoming, withIntermediateDirectories: false)
        watch.start(incoming)
        let newPDF = incoming.appendingPathComponent("1.pdf")
        let newText = incoming.appendingPathComponent("2.txt")
        try FileManager.default.copyItem(at: url, to: newPDF)
        try "one page".write(to: newText, atomically: true, encoding: .utf8)
        watch.scan()
        watch.scan()
        try check(watch.chosen.count == 2 && watch.pageCounts.values.reduce(0, +) == 5, "menu batch counts")
        watch.selected = [watch.pending[0]]
        try check(try watch.prepare(watch.chosen).pageCount == 4, "menu prints only checked arrivals")
        watch.finish(watch.chosen)
        try check(watch.pending.count == 1 && watch.selected.isEmpty, "unchecked arrivals stay pending")
        try "changed content".write(to: newText, atomically: true, encoding: .utf8)
        try reject("changed file cannot be submitted") { _ = try watch.prepare(watch.pending) }
        watch.scan()
        try check(watch.pending.isEmpty, "changed file must stabilize again")
        watch.scan()
        try check(watch.pending.count == 1, "stable replacement reappears once")
        watch.stop()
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
        try checkToolbox(merged, first: first, photo: photo, dir: dir)
        try checkStudio(batch)
        NSApp.setActivationPolicy(.regular)
        NSApp.finishLaunching()
        NSApp.activate(ignoringOtherApps: true)
        if ProcessInfo.processInfo.environment["NIGHTPRINT_CHECK_INSTALL"] == "1" {
            try exerciseInstaller(dir)
        }
        try checkWorkbooks(dir)
        try exerciseUI(dir, image: pixels)
    }

    static func checkToolbox(_ merged: PDFDocument, first: QueueFile, photo: QueueFile, dir: URL) throws {
        let ordered = [5, 0, 1, 2, 4]
        try check(try QueueFile.pages(QueueFile.compactRange(ordered), count: 6) == ordered, "thumbnail order preserved")
        let booklet = LayoutMode.booklet
        let expected: [Int?] = [nil, 0, 1, 6, 5, 2, 3, 4]
        let order = (0..<8).map { booklet.pageIndex(side: $0 / 2, slot: $0 % 2, count: 7) }
        try check(order == expected, "booklet front/back order and padding")
        for n in 1...50 {
            let slots = booklet.outputCount(n) * 2
            let indices = (0..<slots).compactMap { booklet.pageIndex(side: $0 / 2, slot: $0 % 2, count: n) }
            guard indices.sorted() == Array(0..<n), slots % 4 == 0, slots - n < 4 else {
                throw PrintIssue("booklet ordering failed for \(n)")
            }
        }
        try check(try booklet.render(merged).pageCount == 4, "seven-page booklet")
        try check(try booklet.render(photo.source).pageCount == 2, "single page plus blank booklet back")
        let imposed = try LayoutMode.two.render(merged)
        var plan = OutputPlan(mode: .proof, start: 2)
        try check(try plan.document(from: imposed).pageCount == 1, "proof after imposition")
        plan.mode = .resume
        try check(try plan.document(from: imposed).pageCount == 3, "resume includes starting side")
        plan.start = 5
        try reject("invalid resume") { _ = try plan.document(from: imposed) }
        plan.mode = .range
        try reject("blank reprint range") { _ = try plan.document(from: imposed) }
        plan.range = "4,2-3,2"
        try check(try plan.indices(count: 4) == [3,1,2], "range order and duplicate removal")
        plan.mode = .duplex
        try reject("one-sided duplex") { _ = try plan.document(from: photo.source) }
        try check(try plan.indices(count: 7) == [0,2,4,6], "duplex fronts")
        plan.backs = true
        try check(try plan.indices(count: 6) == [1,3,5], "even duplex backs")
        plan.reverseBacks = true
        plan.rotateBacks = true
        try check(try plan.indices(count: 7) == [nil,5,3,1], "reversed backs with blank first")
        let backs = try plan.document(from: merged)
        try check(backs.pageCount == 4 && backs.page(at: 1)?.rotation == 180 && merged.page(at: 5)?.rotation == 0, "rotate backs only")
        let old = dir.appendingPathComponent("NightPrint")
        try FileManager.default.createDirectory(at: old, withIntermediateDirectories: false)
        let separate = try PrintBatch([first, photo, first]).exportSeparately(into: dir, layout: .four)
        let urls = try FileManager.default.contentsOfDirectory(at: separate, includingPropertiesForKeys: nil).sorted { $0.path < $1.path }
        try check(separate.lastPathComponent == "NightPrint 2" && urls.count == 3, "no overwrite and duplicate file names")
        try check(urls.map { PDFDocument(url: $0)?.pageCount ?? 0 } == [2,1,2], "separate export resets layout at file boundaries")
        try check(PDFDocument(url: first.url)?.pageCount == 4, "source file unchanged after split export")
    }
}
