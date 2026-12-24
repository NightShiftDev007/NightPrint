import SwiftUI
import PDFKit
import UniformTypeIdentifiers

struct InvoiceLine: Identifiable {
    let id = UUID()
    let index: Int
    var number = ""
    var date = ""
    var amount = ""
    var included = true
    var note = ""
    init(index:Int, text:String) {
        self.index = index
        func match(_ pattern:String) -> String {
            guard let re = try? NSRegularExpression(pattern:pattern),
                  let result = re.firstMatch(in:text,range:NSRange(text.startIndex...,in:text)),
                  let range = Range(result.range(at:1),in:text) else { return "" }
            return String(text[range])
        }
        number = match(#"(?:发票号码|发票号|票据号码)\s*[:：]?\s*([0-9]{8,20})(?![0-9])"#)
        date = match(#"(20[0-9]{2}\s*[年./-]\s*\d{1,2}\s*[月./-]\s*\d{1,2}日?)"#)
        amount = match(#"(?:小写[）)]?|价税合计|合计金额)\s*[:：]?\s*[￥¥]?\s*([0-9,]+\.[0-9]{2})"#).replacingOccurrences(of:",",with:"")
        if number.isEmpty || date.isEmpty || amount.isEmpty { note = "待核对" }
    }
    static func excludeRepeats(_ lines:inout [InvoiceLine]) {
        var known = Set<String>()
        for i in lines.indices where lines[i].included {
            let code = lines[i].number.trimmingCharacters(in:.whitespacesAndNewlines)
            if !code.isEmpty && !known.insert(code).inserted { lines[i].included = false }
        }
    }
    static func csv(_ rows:[InvoiceLine]) -> String {
        let body = rows.filter(\.included).map { line in
            [String(line.index+1),line.number,line.date,line.amount].map(HistoryView.cell).joined(separator:",")
        }.joined(separator:"\r\n")
        return "\u{feff}原页,发票号码,日期,金额\r\n" + body
    }
}

struct InvoiceView: View {
    let document:PDFDocument
    let save:(PDFDocument)throws->Void
    let send:(PDFDocument)throws->Void
    @Environment(\.dismiss) private var dismiss
    @State private var rows = [InvoiceLine]()
    @State private var active = 0
    @State private var mode = LayoutMode.two
    @State private var done = false
    @State private var failure:String?
    @State private var result:PDFDocument?
    private var checked:[InvoiceLine] { rows.filter(\.included) }
    private func compose() throws -> PDFDocument {
        let selected = PDFDocument()
        for line in checked {
            guard let copy = document.page(at:line.index)?.copy() as? PDFPage else { throw PrintIssue("无法读取发票页面。") }
            selected.insert(copy,at:selected.pageCount)
        }
        return try mode.render(selected)
    }
    private func exportCSV() {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = "发票清单.csv"
        panel.allowedContentTypes = [.commaSeparatedText]
        if panel.runModal() == .OK, let url = panel.url {
            do { try InvoiceLine.csv(rows).write(to:url,atomically:true,encoding:.utf8) }
            catch { failure = error.localizedDescription }
        }
    }
    @ViewBuilder private var editor: some View {
        VStack(alignment:.leading,spacing:10) {
            Text("每页按一张发票识别。修改仅用于清单和查重，请核对号码、日期和金额。").foregroundStyle(.secondary)
            HStack {
                Button("按号码排除重复项") { InvoiceLine.excludeRepeats(&rows) }.disabled(!done)
                Button("全选") { for i in rows.indices { rows[i].included = true } }
                Spacer()
                Text("已选 \(checked.count) / \(document.pageCount)")
            }
            List($rows) { $line in
                HStack {
                    Toggle("",isOn:$line.included).labelsHidden()
                    Button("第 \(line.index+1) 页") { active = line.index }.buttonStyle(.link)
                    TextField("发票号码", text:$line.number).frame(minWidth:155)
                    TextField("日期",text:$line.date).frame(width:106)
                    TextField("金额",text:$line.amount).frame(width:82)
                }.textFieldStyle(.roundedBorder).padding(.vertical,5)
            }
            if !done { ProgressView(value:Double(rows.count),total:Double(document.pageCount)) }
            HStack {
                Picker("排版",selection:$mode) {
                    ForEach([LayoutMode.original,.fit,.two,.four],id:\.self) { Text($0.rawValue).tag($0) }
                }.fixedSize()
                Spacer()
                Button("导出 CSV",action:exportCSV)
                Button("核对成品") { do { result = try compose() } catch { failure = error.localizedDescription } }.buttonStyle(.borderedProminent)
            }.disabled(!done || checked.isEmpty)
        }
    }
    var body: some View {
        VStack {
            HStack {
                Text("发票打印").font(.title2.bold())
                Spacer()
                if let result {
                    Button("返回清单") { self.result = nil }
                    Button("导出 PDF") { do { try save(result) } catch { failure = error.localizedDescription } }
                    Button("打印…") { do { try send(result) } catch { failure = error.localizedDescription } }
                }
                Button("关闭") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            if let result { DocumentPreview(document:result) }
            else {
                HStack {
                    editor.frame(width:560)
                    if let page = document.page(at:active) {
                        Image(nsImage:page.thumbnail(of:CGSize(width:720,height:1040),for:.cropBox)).resizable().scaledToFit()
                    }
                }
            }
        }.padding().frame(width:930,height:550).modifier(ProblemAlert(message:$failure))
        .task {
            for i in 0..<document.pageCount {
                if Task.isCancelled { return }
                guard let page = document.page(at:i) else { continue }
                var text = page.string ?? ""
                if text.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty {
                    let bitmap = page.thumbnail(of:CGSize(width:2000,height:2000),for:.cropBox)
                    if let cg = bitmap.cgImage(forProposedRect:nil,context:nil,hints:nil) {
                        text = (try? await Task.detached { try OfflineOCR.recognize(cg).map(\.text).joined(separator:"\n") }.value) ?? ""
                    }
                }
                rows.append(InvoiceLine(index:i,text:text))
                await Task.yield()
            }
            done = true
        }
    }
}
