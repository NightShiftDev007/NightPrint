import AppKit
import PDFKit
import Vision
import SwiftUI
import CoreText

enum LayoutMode: String, CaseIterable {
    case original = "原始页面"
    case fit = "适配 A4"
    case two = "A4 每面 2 页"
    case four = "A4 每面 4 页"
    case booklet = "A4 对折小册子"
    var slots: Int {
        switch self { case .two, .booklet: return 2; case .four: return 4; default: return 1 }
    }

    func outputCount(_ count: Int) -> Int {
        if self == .booklet { return ((count + 3) / 4) * 2 }
        return (count + slots - 1) / slots
    }

    // 对折后从左向右阅读。每张纸从外向内分别放置正反面，尾部不足四页时留空。
    func pageIndex(side: Int, slot: Int, count: Int) -> Int? {
        let index: Int
        if self == .booklet {
            let outer = outputCount(count) * 2 - 1 - side
            index = (side.isMultiple(of: 2) == (slot == 0)) ? outer : side
        } else {
            index = side * slots + slot
        }
        return index < count ? index : nil
    }

    func render(_ pdf: PDFDocument) throws -> PDFDocument {
        if self == .original { return pdf }
        var sheet = CGRect(x: 0, y: 0, width: slots == 2 ? 842 : 595, height: slots == 2 ? 595 : 842)
        let columns = slots > 1 ? 2 : 1
        let rows = slots / columns
        let width = sheet.width / CGFloat(columns)
        let height = sheet.height / CGFloat(rows)
        let data = NSMutableData()
        let failed = PrintIssue("无法完成拼版，请检查原件或改用原始页面。")
        guard let sink = CGDataConsumer(data: data), let context = CGContext(consumer: sink, mediaBox: &sheet, nil) else { throw failed }
        for side in 0..<outputCount(pdf.pageCount) {
            context.beginPDFPage(nil)
            for slot in 0..<slots {
                guard let index = pageIndex(side: side, slot: slot, count: pdf.pageCount) else { continue }
                guard let page = pdf.page(at: index) else { throw failed }
                let bounds = page.bounds(for: .cropBox)
                guard bounds.width > 0, bounds.height > 0 else { throw failed }
                let rotated = page.rotation % 180 != 0
                let w = rotated ? bounds.height : bounds.width
                let h = rotated ? bounds.width : bounds.height
                let scale = min((width - 28) / w, (height - 28) / h)
                let x = CGFloat(slot % columns) * width + (width - w * scale) / 2
                let y = CGFloat(rows - 1 - slot / columns) * height + (height - h * scale) / 2
                context.saveGState()
                context.translateBy(x: x, y: y)
                context.scaleBy(x: scale, y: scale)
                page.draw(with: .cropBox, to: context)
                context.restoreGState()
            }
            context.endPDFPage()
        }
        context.closePDF()
        guard let output = PDFDocument(data: data as Data), output.pageCount == outputCount(pdf.pageCount) else { throw failed }
        return output
    }
}

enum OfflineOCR {
    struct Line {
        let text: String
        let bounds: CGRect
    }
    static func recognize(_ image: CGImage) throws -> [Line] {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        request.recognitionLanguages = ["zh-Hans", "en-US"]
        request.usesLanguageCorrection = true
        try VNImageRequestHandler(cgImage: image, options: [:]).perform([request])
        return (request.results ?? []).compactMap { observation in
            guard let text = observation.topCandidates(1).first?.string else { return nil }
            return Line(text: text, bounds: observation.boundingBox)
        }
    }

    static func searchablePage(_ page: PDFPage, lines: [Line]) throws -> PDFPage {
        let failed = PrintIssue("无法生成文字层。")
        if lines.isEmpty || !(page.string ?? "").trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            guard let copy = page.copy() as? PDFPage else { throw failed }
            return copy
        }
        let size = page.bounds(for: .cropBox).size
        let rotated = page.rotation % 180 != 0
        var rect = CGRect(origin: .zero, size: rotated ? CGSize(width: size.height, height: size.width) : size)
        let data = NSMutableData()
        guard let sink = CGDataConsumer(data: data), let ctx = CGContext(consumer: sink, mediaBox: &rect, nil) else { throw failed }
        ctx.beginPDFPage(nil)
        // PDFKit 可能忽略以 invisible 模式绘制的文字。先写入可搜索的文字，
        // 再用白色纸面和原稿覆盖，保持扫描图的打印外观。
        for text in lines {
            let box = text.bounds.applying(CGAffineTransform(scaleX: rect.width, y: rect.height))
            guard box.width > 0, box.height > 0 else { continue }
            let line = CTLineCreateWithAttributedString(NSAttributedString(string: text.text, attributes: [.font: NSFont.systemFont(ofSize: box.height)]))
            var ascent: CGFloat = 0, descent: CGFloat = 0
            let width = CGFloat(CTLineGetTypographicBounds(line, &ascent, &descent, nil))
            guard width > 0 else { continue }
            ctx.saveGState()
            ctx.translateBy(x: box.minX, y: box.minY)
            ctx.scaleBy(x: box.width / width, y: box.height / max(1, ascent + descent))
            ctx.textMatrix = .identity
            ctx.textPosition = CGPoint(x: 0, y: descent)
            ctx.setTextDrawingMode(.fill)
            CTLineDraw(line, ctx)
            ctx.restoreGState()
        }
        ctx.setFillColor(CGColor(gray: 1, alpha: 1))
        ctx.fill(rect)
        page.draw(with: .cropBox, to: ctx)
        ctx.endPDFPage()
        ctx.closePDF()
        guard let pdf = PDFDocument(data: data as Data),
              let output = pdf.page(at: 0)?.copy() as? PDFPage else { throw failed }
        guard !(pdf.string ?? "").isEmpty else { throw PrintIssue("生成的 PDF 缺少可搜索文字。") }
        return output
    }
}

struct OCRView: View {
    let document: PDFDocument
    let sources: [URL]
    @Environment(\.dismiss) private var dismiss
    @State private var text = ""
    @State private var processed = 0
    @State private var done = false
    @State private var resultPDF = PDFDocument()
    @State private var errorText: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Label("离线文字识别", systemImage: "text.viewfinder").font(.headline)
                Spacer()
                Text("\(processed) / \(document.pageCount) 页").monospacedDigit()
                Button("导出识别 PDF") {
                    let panel = NSSavePanel()
                    panel.directoryURL = LocalData.outputs
                    panel.allowedContentTypes = [.pdf]
                    panel.nameFieldStringValue = "NightPrint-OCR.pdf"
                    if panel.runModal() == .OK, let url = panel.url {
                        do { try exportPDF(resultPDF, to: url, sources: sources) }
                        catch { errorText = error.localizedDescription }
                    }
                }.disabled(!done || resultPDF.pageCount != document.pageCount)
                Button("复制文字") {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(text, forType: .string)
                }.disabled(text.isEmpty)
                Button(done ? "完成" : "停止并关闭") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            if !done { ProgressView(value: Double(processed), total: Double(document.pageCount)) }
            ScrollView { Text(text).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading) }.frame(maxHeight: .infinity)
            Text("处理所选原件的全部页面。仅在无文字层的页面添加识别结果，请对照原件核对。").foregroundStyle(.secondary)
        }.padding().frame(width: 680, height: 500)
        .alert("导出失败", isPresented: Binding(get: { errorText != nil }, set: { if !$0 { errorText = nil } })) {
            Button("好") { errorText = nil }
        } message: { Text(errorText ?? "") }
        .task {
            for index in 0..<document.pageCount {
                if Task.isCancelled { return }
                do {
                    guard let page = document.page(at: index) else { throw PrintIssue("无法读取页面") }
                    let size = page.bounds(for: .cropBox).size
                    let scale = 2400 / max(size.width, size.height, 1)
                    let bitmap = page.thumbnail(of: CGSize(width: size.width * scale, height: size.height * scale), for: .cropBox)
                    guard let image = bitmap.cgImage(forProposedRect: nil, context: nil, hints: nil) else { throw PrintIssue("无法生成识别图像") }
                    let result = try await Task.detached(priority: .userInitiated) {
                        try OfflineOCR.recognize(image)
                    }.value
                    if Task.isCancelled { return }
                    resultPDF.insert(try OfflineOCR.searchablePage(page, lines: result), at: resultPDF.pageCount)
                    text += "第 \(index + 1) 页\n" + (result.isEmpty ? "未识别到文字" : result.map(\.text).joined(separator: "\n")) + "\n\n"
                } catch { text += "第 \(index + 1) 页 · \(error.localizedDescription)\n\n" }
                processed = index + 1
            }
            done = true
        }
    }
}

struct HistoryItem: Identifiable, Codable {
    let id: UUID
    let time: Date
    let name: String
    let pages: Int
}

final class History: ObservableObject {
    @Published private(set) var records: [HistoryItem] = []
    @Published var failure: String?
    private var readable = false
    init() { reload() }
    func reload() {
        do {
            records = []
            if let data = try LocalData.load(LocalData.history) {
                records = try JSONDecoder().decode([HistoryItem].self, from: data)
            }
            readable = true
            failure = nil
        } catch {
            readable = false
            failure = "无法读取打印历史，未覆盖原记录。\(error.localizedDescription)"
        }
    }
    private func write(_ values: [HistoryItem]) {
        guard readable else { return }
        do {
            try LocalData.store(JSONEncoder().encode(values), key: LocalData.history)
            records = values
            failure = nil
        } catch { failure = error.localizedDescription }
    }
    func add(_ name: String, pages: Int) {
        write([HistoryItem(id: UUID(), time: Date(), name: name, pages: pages)] + Array(records.prefix(199)))
    }
    func clear() {
        write([])
    }
}

struct HistoryView: View {
    @ObservedObject var history: History
    @Environment(\.dismiss) private var dismiss
    @State private var confirm = false
    var body: some View {
        VStack(spacing: 12) {
            HStack {
                Text("打印历史").font(.headline)
                Spacer()
                Button("清空记录") { confirm = true }.disabled(history.records.isEmpty)
                Button("完成") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            if let error = history.failure { Text(error).foregroundStyle(.orange) }
            if history.records.isEmpty {
                Text("暂无提交记录").frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                List(history.records) { item in
                    HStack {
                        Text(item.time, format: .dateTime.month().day().hour().minute()).foregroundStyle(.secondary)
                        Text(item.name).lineLimit(1).truncationMode(.middle)
                        Spacer()
                        Text("\(item.pages) 页").monospacedDigit()
                    }
                }
            }
            Text("仅在本机记录最近 200 次系统打印操作。页数按输出文档统计，不代表设备实际出纸。")
                .font(.caption).foregroundStyle(.secondary)
        }.padding().frame(width: 620, height: 430)
        .confirmationDialog("清空本机打印记录？", isPresented: $confirm, titleVisibility: .visible) {
            Button("清空", role: .destructive) { history.clear() }
        }
    }
}
