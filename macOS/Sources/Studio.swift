import SwiftUI
import PDFKit
import CoreText

enum StudioTool: String, CaseIterable, Identifiable {
    case sets = "整套打印", grid = "跨文件拼版", size = "精确尺寸", pages = "页面编排"
    case proof = "试打", resume = "续打与补打", duplex = "手动双面", preview = "整批预览"
    case card = "证件打印", photo = "照片排版", stamp = "水印与页码", cover = "封面与目录"
    case export = "PDF 合并导出", separate = "分别导出", ocr = "离线 OCR", check = "打印检查"
    case invoice = "发票打印"
    case printer = "打印机管理", calibration = "打印校准", usage = "打印用量", settings = "配置向导"
    var id: String { rawValue }
    var details: (String, String) {
        switch self {
        case .sets: return ("square.stack.3d.up", "整批重复、分套、正面起印")
        case .grid: return ("square.grid.3x3", "自定义行列、间距与裁线")
        case .size: return ("ruler", "按毫米设置尺寸和位置")
        case .pages: return ("rectangle.on.rectangle", "排序、旋转、复制、插空白")
        case .proof: return ("doc.text.magnifyingglass", "先试印指定的一面")
        case .resume: return ("play.circle", "从断点继续或指定范围")
        case .duplex: return ("arrow.triangle.2.circlepath", "分两次打印正反面")
        case .preview: return ("rectangle.split.2x1", "按纸张核对正反面")
        case .card: return ("person.text.rectangle", "双面同纸、裁剪与用途水印")
        case .photo: return ("photo", "证件照和常用照片尺寸")
        case .stamp: return ("textformat", "文字水印、透明度和页脚")
        case .cover: return ("book", "标题封面和文件目录")
        case .export: return ("doc.on.doc", "按当前排版合并为 PDF")
        case .separate: return ("folder", "逐份排版、保留文件名")
        case .ocr: return ("text.viewfinder", "识别当前文件并导出文字层")
        case .check: return ("checkmark.shield", "核对文件、页数和来源状态")
        case .invoice: return ("doc.text.magnifyingglass","识别、核对、查重和导出清单")
        case .printer: return ("printer", "选择设备和查看默认设备")
        case .calibration: return ("scope", "A4 标尺与进纸方向测试")
        case .usage: return ("chart.bar", "按日期与设备汇总记录")
        case .settings: return ("gearshape", "登录启动、关闭和本机数据")
        }
    }
}

struct StudioInput: Identifiable {
    let id = UUID()
    let tool: StudioTool
    let source: PDFDocument
    let sections: [(name: String, start: Int)]
    init(_ tool: StudioTool, batch: PrintBatch?) throws {
        self.tool = tool
        if let batch {
            source = try batch.compose()
            var start = 1
            sections = batch.entries.map { entry in
                defer { start += entry.pages.count * entry.file.copies }
                return (entry.file.name, start)
            }
        } else {
            guard tool == .calibration else { throw PrintIssue("请先勾选文件。") }
            source = PDFDocument()
            sections = []
        }
    }
}

struct StudioOptions: Equatable {
    struct Page: Identifiable, Equatable {
        let id = UUID()
        var index: Int?
        var rotation = 0
    }
    var pages: [Page] = []
    var sets = 2
    var front = true
    var columns = 2
    var rows = 2
    var gap = 3
    var guides = true
    var width = 85
    var height = 54
    var offsetX = 0
    var offsetY = 0
    var fit = false
    var photo = 0
    var watermark = "仅供核对"
    var alpha = 25.0
    var numbers = true
    var repeatMark = false
    var title = "打印资料"
    var directory = true
    static let sizes = [("一寸",25,35),("二寸",35,49),("小二寸",33,48),("5 寸",89,127),("6 寸",102,152),("7 寸",127,178)]
    static let mm = CGFloat(72.0 / 25.4)
    static let paper = CGRect(x: 0, y: 0, width: 210*mm, height: 297*mm)

    func render(_ input: StudioInput) throws -> PDFDocument {
        let src = input.source
        let output = PDFDocument()
        let error = PrintIssue("无法生成版面，请检查输入和尺寸。")
        func append(_ page: PDFPage) throws {
            guard output.pageCount < 2000 else { throw PrintIssue("超过 2000 个输出面，请分批处理。") }
            output.insert(page, at: output.pageCount)
        }
        func copy(_ index: Int) throws -> PDFPage {
            guard let p = src.page(at: index)?.copy() as? PDFPage else { throw error }
            return p
        }
        func blank(_ previous: PDFPage?) -> PDFPage {
            let p = PDFPage()
            p.setBounds(previous?.bounds(for: .mediaBox) ?? Self.paper, for: .mediaBox)
            p.rotation = previous?.rotation ?? 0
            return p
        }
        if input.tool == .sets {
            guard src.pageCount * sets <= 2000 else { throw PrintIssue("整套输出超过 2000 面。") }
            for n in 0..<sets {
                if front && n > 0 && !output.pageCount.isMultiple(of: 2) { try append(blank(src.page(at: src.pageCount-1))) }
                for i in 0..<src.pageCount { try append(copy(i)) }
            }
            return output
        }
        if input.tool == .pages {
            guard !pages.isEmpty else { throw PrintIssue("至少保留一页。") }
            for entry in pages {
                let page = try entry.index.map(copy) ?? blank(output.pageCount > 0 ? output.page(at: output.pageCount-1) : src.page(at: 0))
                page.rotation = (page.rotation + entry.rotation) % 360
                try append(page)
            }
            return output
        }
        let data = NSMutableData()
        var area = Self.paper
        guard let sink = CGDataConsumer(data: data), let ctx = CGContext(consumer: sink, mediaBox: &area, nil) else { throw error }
        func begin(_ size: CGRect = Self.paper) {
            var box = size
            let bytes = Data(bytes: &box, count: MemoryLayout<CGRect>.size)
            ctx.beginPDFPage([kCGPDFContextMediaBox as String: bytes] as CFDictionary)
            ctx.textMatrix = .identity
        }
        func label(_ string: String, _ size: CGFloat, _ x: CGFloat, _ y: CGFloat, center: Bool = false, limit: CGFloat = 480) {
            let line = CTLineCreateWithAttributedString(NSAttributedString(string: string, attributes: [.font: NSFont.systemFont(ofSize: size), .foregroundColor: NSColor.black]))
            let length = CGFloat(CTLineGetTypographicBounds(line,nil,nil,nil))
            ctx.saveGState()
            ctx.translateBy(x: x, y: y)
            ctx.scaleBy(x: min(1,limit/max(1,length)), y: 1)
            ctx.textMatrix = .identity
            ctx.textPosition = CGPoint(x: center ? -length/2 : 0, y: 0)
            CTLineDraw(line,ctx)
            ctx.restoreGState()
        }
        func bounds(_ page: PDFPage) -> CGRect {
            let b = page.bounds(for: .cropBox)
            return CGRect(origin: .zero, size: page.rotation % 180 == 0 ? b.size : CGSize(width: b.height, height: b.width))
        }
        func place(_ i: Int, _ box: CGRect, crop: Bool, border: Bool) throws {
            guard let page = src.page(at: i) else { throw error }
            let b = bounds(page)
            guard b.width > 0, b.height > 0 else { throw error }
            let sx = box.width / b.width, sy = box.height / b.height
            let scale = crop ? max(sx,sy) : min(sx,sy)
            ctx.saveGState()
            ctx.clip(to: box)
            ctx.translateBy(x: box.midX - b.width * scale/2, y: box.midY - b.height * scale/2)
            ctx.scaleBy(x: scale, y: scale)
            page.draw(with: .cropBox, to: ctx)
            ctx.restoreGState()
            if border { ctx.setStrokeColor(gray: 0.6, alpha: 1); ctx.stroke(box, width: 0.35) }
        }
        let paper = Self.paper, m = Self.mm
        switch input.tool {
        case .cover:
            begin()
            label(title,32,paper.midX,480,center:true)
            label("\(input.sections.count) 份文档 · 正文 \(src.pageCount) 页",14,paper.midX,425,center:true)
            ctx.endPDFPage()
            if directory {
                let offset = 1 + (input.sections.count+24)/25
                for (n, entry) in input.sections.enumerated() {
                    if n % 25 == 0 { begin(); label("目录",24,46,772) }
                    let y = 720-CGFloat(n%25)*27
                    label(entry.name,12,46,y,limit:420)
                    label("\(entry.start+offset)",12,510,y)
                    if n%25 == 24 || n == input.sections.count-1 { ctx.endPDFPage() }
                }
            }
        case .stamp:
            for i in 0..<src.pageCount {
                guard let page = src.page(at: i) else { throw error }
                let box = bounds(page)
                begin(box)
                try place(i,box,crop:false,border:false)
                if !watermark.isEmpty {
                    let n = repeatMark ? 3 : 1
                    for row in 0..<n {
                        for col in 0..<n {
                            ctx.saveGState()
                            ctx.translateBy(x: box.width*(CGFloat(col)+0.5)/CGFloat(n), y: box.height*(CGFloat(row)+0.5)/CGFloat(n))
                            ctx.rotate(by: .pi/7)
                            ctx.setAlpha(alpha/100)
                            label(watermark,repeatMark ? 18 : 40,0,0,center:true,limit:box.width*0.78/CGFloat(n))
                            ctx.restoreGState()
                        }
                    }
                }
                if numbers { label("\(i+1) / \(src.pageCount)",10,box.midX,12,center:true) }
                ctx.endPDFPage()
            }
        case .calibration:
            begin()
            label("↑   NightPrint   ·   A4 进纸方向",22,paper.midX,740,center:true)
            label("请按实际大小打印，量取方框边长，应为 100 mm",13,paper.midX,684,center:true)
            let origin = paper.midX - 50*m
            ctx.stroke(CGRect(x:origin,y:340,width:100*m,height:100*m),width:0.5)
            for i in 0...100 {
                let x = origin + CGFloat(i)*m
                ctx.move(to:CGPoint(x:x,y:340))
                ctx.addLine(to:CGPoint(x:x,y:i%10 == 0 ? 320 : 332))
                if i%10 == 0 { label("\(i)",9,x,300,center:true) }
            }
            ctx.strokePath()
            ctx.endPDFPage()
        case .size:
            let w = CGFloat(width)*m, h = CGFloat(height)*m
            let cell = CGRect(x:paper.midX-w/2+CGFloat(offsetX)*m, y:paper.midY-h/2-CGFloat(offsetY)*m, width:w,height:h)
            guard paper.contains(cell) else { throw PrintIssue("成品超出 A4，请缩小尺寸或偏移。") }
            for i in 0..<src.pageCount {
                begin()
                try place(i,cell,crop:fit,border:guides)
                ctx.endPDFPage()
            }
        case .grid, .photo:
            let isPhoto = input.tool == .photo
            let spacing = CGFloat(gap)*m
            let preset = Self.sizes[photo]
            let cols = isPhoto ? Int((190+gap)/(preset.1+gap)) : columns
            let lines = isPhoto ? Int((277+gap)/(preset.2+gap)) : rows
            let w = isPhoto ? CGFloat(preset.1)*m : (190*m+spacing)/CGFloat(cols)-spacing
            let h = isPhoto ? CGFloat(preset.2)*m : (277*m+spacing)/CGFloat(lines)-spacing
            let x = (paper.width+spacing-CGFloat(cols)*(w+spacing))/2
            let top = (paper.height+spacing-CGFloat(lines)*(h+spacing))/2
            for start in stride(from: 0, to: src.pageCount, by: isPhoto ? 1 : cols*lines) {
                begin()
                for j in 0..<(cols*lines) {
                    let i = isPhoto ? start : start+j
                    if i >= src.pageCount { break }
                    let box = CGRect(x:x+CGFloat(j%cols)*(w+spacing),y:paper.height-top-h-CGFloat(j/cols)*(h+spacing),width:w,height:h)
                    try place(i,box,crop:isPhoto || fit,border:guides)
                }
                ctx.endPDFPage()
            }
        default: throw error
        }
        ctx.closePDF()
        guard let generated = PDFDocument(data:data as Data), generated.pageCount > 0 else { throw error }
        if input.tool != .cover { return generated }
        for i in 0..<generated.pageCount { if let p = generated.page(at:i)?.copy() as? PDFPage { try append(p) } }
        for i in 0..<src.pageCount { try append(copy(i)) }
        return output
    }
}
