import SwiftUI
import Vision
import PDFKit
import CoreImage
import CoreText

struct CardFace {
    static let full = [CGPoint(x: 0, y: 1), CGPoint(x: 1, y: 1), CGPoint(x: 1, y: 0), CGPoint.zero]
    let image: CGImage
    var corners = full

    static func read(_ url: URL) throws -> CardFace {
        guard let input = CIImage(contentsOf: url, options: [.applyOrientationProperty: true]),
              let image = CIContext().createCGImage(input, from: input.extent) else { throw PrintIssue("无法读取证件图片。") }
        var face = CardFace(image: image)
        face.detect()
        return face
    }

    mutating func detect() {
        let request = VNDetectRectanglesRequest()
        request.maximumObservations = 1
        request.minimumAspectRatio = 0.45
        request.maximumAspectRatio = 0.82
        request.minimumSize = 0.2
        try? VNImageRequestHandler(cgImage: image, options: [:]).perform([request])
        if let box = request.results?.first {
            corners = [box.topLeft, box.topRight, box.bottomRight, box.bottomLeft]
        } else { corners = Self.full }
    }

    mutating func rotate() {
        corners.insert(corners.removeLast(), at: 0)
    }

    func corrected() throws -> CGImage {
        let invalid = PrintIssue("四角交叉或过于接近，请调整裁剪范围。")
        guard corners.count == 4 else { throw invalid }
        for i in corners.indices {
            let a = corners[i], b = corners[(i+1)%4], c = corners[(i+2)%4]
            let cross = (b.x-a.x)*(c.y-b.y) - (b.y-a.y)*(c.x-b.x)
            guard cross < -0.001 else { throw invalid }
        }
        let input = CIImage(cgImage: image)
        let keys = ["inputTopLeft", "inputTopRight", "inputBottomRight", "inputBottomLeft"]
        var parameters: [String: Any] = [:]
        for (key, point) in zip(keys, corners) {
            parameters[key] = CIVector(x: point.x * input.extent.width, y: point.y * input.extent.height)
        }
        let corrected = input.applyingFilter("CIPerspectiveCorrection", parameters: parameters)
        guard corrected.extent.width > 0, corrected.extent.height > 0,
              let result = CIContext().createCGImage(corrected, from: corrected.extent) else { throw invalid }
        return result
    }
}

enum CardPrint {
    static let mm: CGFloat = 72 / 25.4
    static let paper = CGRect(x: 0, y: 0, width: 210 * mm, height: 297 * mm)
    static func rect(_ index: Int) -> CGRect {
        CGRect(x: (210 - 85.6) * mm / 2, y: (297 - 53.98 - 54 - 74 * CGFloat(index)) * mm, width: 85.6 * mm, height: 53.98 * mm)
    }
    // 水印和裁剪后的图像一起栅格化，导出的 PDF 不嵌入裁剪区域外的原图。
    static func flatten(_ image: CGImage, watermark: String) throws -> CGImage {
        let failed = PrintIssue("无法制作证件版面。")
        guard let ctx = CGContext(data: nil, width: 1011, height: 638, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { throw failed }
        let bounds = CGRect(x: 0, y: 0, width: 1011, height: 638)
        ctx.setFillColor(CGColor(gray: 1, alpha: 1))
        ctx.fill(bounds)
        ctx.interpolationQuality = .high
        ctx.draw(image, in: bounds)
        let text = watermark.trimmingCharacters(in: .whitespacesAndNewlines)
        if !text.isEmpty {
            let line = CTLineCreateWithAttributedString(NSAttributedString(string: text, attributes: [
                .font: NSFont.systemFont(ofSize: 52, weight: .semibold),
                .foregroundColor: NSColor.systemRed.withAlphaComponent(0.46)
            ]))
            let width = CGFloat(CTLineGetTypographicBounds(line, nil, nil, nil))
            let scale = min(1, 910 / max(1, width))
            ctx.translateBy(x: bounds.midX, y: bounds.midY)
            ctx.rotate(by: .pi / 8)
            ctx.scaleBy(x: scale, y: scale)
            ctx.textPosition = CGPoint(x: -width/2, y: -18)
            CTLineDraw(line, ctx)
        }
        guard let output = ctx.makeImage() else { throw failed }
        return output
    }

    static func compose(_ faces: [CardFace], watermark: String) throws -> PDFDocument {
        guard (1...2).contains(faces.count) else { throw PrintIssue("请选择一张或两张证件图片。") }
        var area = paper
        let data = NSMutableData()
        let failed = PrintIssue("无法生成证件 PDF。")
        guard let sink = CGDataConsumer(data: data), let ctx = CGContext(consumer: sink, mediaBox: &area, nil) else { throw failed }
        let cards = try faces.map { try flatten($0.corrected(), watermark: watermark) }
        ctx.beginPDFPage(nil)
        for (index, image) in cards.enumerated() { ctx.draw(image, in: rect(index)) }
        ctx.endPDFPage()
        ctx.closePDF()
        guard let pdf = PDFDocument(data: data as Data), pdf.pageCount == 1 else { throw failed }
        return pdf
    }
}

struct CardCrop: View {
    @Binding var face: CardFace
    var body: some View {
        GeometryReader { proxy in
            let scale = min(proxy.size.width / CGFloat(face.image.width), proxy.size.height / CGFloat(face.image.height))
            let width = CGFloat(face.image.width) * scale
            let height = CGFloat(face.image.height) * scale
            let x = (proxy.size.width - width) / 2
            let y = (proxy.size.height - height) / 2
            let points = face.corners.map { CGPoint(x: x + $0.x * width, y: y + (1-$0.y)*height) }
            ZStack(alignment: .topLeading) {
                Image(decorative: face.image, scale: 1).resizable().frame(width: width, height: height).offset(x: x, y: y)
                Path { path in path.addLines(points); path.closeSubpath() }
                    .stroke(Color.cyan, lineWidth: 2)
                ForEach(0..<4, id: \.self) { i in
                    Circle().fill(Color.blue).overlay(Circle().stroke(Color.white, lineWidth: 2))
                        .frame(width: 16, height: 16).padding(6).contentShape(Rectangle()).position(points[i])
                        .gesture(DragGesture(minimumDistance: 0, coordinateSpace: .named("crop")).onChanged { drag in
                            face.corners[i] = CGPoint(x: min(1, max(0, (drag.location.x-x)/width)),
                                                      y: 1-min(1, max(0, (drag.location.y-y)/height)))
                        })
                }
            }.frame(width: proxy.size.width, height: proxy.size.height, alignment: .topLeading).coordinateSpace(name: "crop")
        }
    }
}

struct CardStudio: View {
    let history: History
    let sources: [URL]
    @Environment(\.dismiss) private var dismiss
    @State private var images = [CardFace?](repeating: nil, count: 2)
    @State private var index = 0
    @State private var mark = ""
    @State private var privacy = true
    @State private var result: PDFDocument?
    @State private var failure: String?
    @State private var revision = 0
    @AppStorage("savePrintHistory") private var saveHistory = true

    init(history: History, sources: [URL], front: CardFace? = nil) {
        self.history = history
        self.sources = sources
        _images = State(initialValue: [front, nil])
    }

    private func rebuild() { result = nil; revision += 1 }
    private func choose() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.png, .jpeg, .heic]
        if panel.runModal() == .OK, let url = panel.url {
            do { images[index] = try CardFace.read(url); rebuild() }
            catch { failure = error.localizedDescription }
        }
    }
    var body: some View {
        VStack(spacing: 14) {
            HStack {
                Label("证件打印", systemImage: "person.text.rectangle").font(.title2.bold())
                Spacer()
                Text("A4 · 85.60 × 53.98 mm").foregroundStyle(.secondary)
                Button("返回") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            HStack(spacing: 18) {
                VStack(alignment: .leading, spacing: 12) {
                    Picker("编辑", selection: $index) {
                        Text("正面").tag(0)
                        Text("背面").tag(1)
                    }.pickerStyle(.segmented).labelsHidden()
                    HStack {
                        Button("选择图片…") { choose() }
                        Button("重新检测") { images[index]?.detect(); rebuild() }.disabled(images[index] == nil)
                        Button("旋转") { images[index]?.rotate(); rebuild() }.disabled(images[index] == nil).testPoint("rotate")
                        Button("移除") { images[index] = nil; rebuild() }.disabled(images[index] == nil)
                    }
                    ZStack {
                        Color(nsColor: .underPageBackgroundColor)
                        if let face = images[index] {
                            CardCrop(face: Binding(get: { images[index] ?? face }, set: { images[index] = $0; rebuild() })).padding(16)
                        } else { Button(index == 0 ? "添加正面" : "添加背面（可选）") { choose() } }
                    }.clipShape(RoundedRectangle(cornerRadius: 8))
                    Text("拖动四角校正边缘，右侧核对方向。打印时请选择 A4 和实际大小。").foregroundStyle(.secondary)
                    TextField("用途水印（可选）", text: $mark).textFieldStyle(.roundedBorder).onChange(of: mark) { _ in rebuild() }
                    Toggle("隐私模式 · 本次不写入 NightPrint 打印历史", isOn: $privacy).testPoint(privacy ? "private-on" : "private-off")
                }.frame(width: 422)
                if let result { DocumentPreview(document: result).testPoint("card-preview-\(revision)") }
                else { Text("同纸排版预览").frame(maxWidth: .infinity, maxHeight: .infinity).background(Color(nsColor: .underPageBackgroundColor)) }
            }
            HStack {
                Text("导出的文件和系统打印队列仍可能保留内容。").foregroundStyle(.secondary)
                Spacer()
                Button("导出 PDF") {
                    guard let result else { return }
                    let panel = NSSavePanel()
                    panel.directoryURL = LocalData.outputs
                    panel.allowedContentTypes = [.pdf]
                    panel.nameFieldStringValue = "证件排版.pdf"
                    if panel.runModal() == .OK, let url = panel.url {
                        do { try exportPDF(result, to: url, sources: sources) } catch { failure = error.localizedDescription }
                    }
                }.disabled(result == nil)
                Button("打印证件…") {
                    guard let result else { return }
                    do {
                        let job = try printOperation(for: result, actualSize: true)
                        if job.run() && !privacy && saveHistory { history.add("证件打印", pages: 1) }
                    } catch { failure = error.localizedDescription }
                }.buttonStyle(.borderedProminent).disabled(result == nil)
            }
        }.padding(18).frame(width: 868, height: 568)
        .modifier(ProblemAlert(message: $failure))
        .task(id: revision) {
            guard images.contains(where: { $0 != nil }) else { return }
            do {
                try await Task.sleep(nanoseconds: 180_000_000)
                try Task.checkCancellation()
                result = try CardPrint.compose(images.compactMap { $0 }, watermark: mark)
            } catch is CancellationError { return }
            catch { failure = error.localizedDescription }
        }
    }
}
