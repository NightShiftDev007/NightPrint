import SwiftUI
import PDFKit
import UniformTypeIdentifiers

struct HistoryView: View {
    @ObservedObject var history: History
    let query: String
    let restore: (TaskFile) -> Void
    @State private var days = 0
    @State private var printer = ""
    @State private var confirm = false
    @State private var load: HistoryItem?
    @State private var problem: String?
    @AppStorage("keepTaskPaths") private var remember = false
    var matches: [HistoryItem] {
        history.records.filter { item in
            (days == 0 || item.time >= Calendar.current.date(byAdding:.day,value:-days,to:Date())!) &&
            (printer.isEmpty || item.printer == printer) &&
            (query.isEmpty || (item.name + (item.printer ?? "")).localizedCaseInsensitiveContains(query))
        }
    }
    static func cell(_ value:String) -> String {
            let unsafe = value.trimmingCharacters(in:.whitespacesAndNewlines).first.map { "=+-@".contains($0) } ?? false
            return "\"" + (unsafe ? "'" : "") + value.replacingOccurrences(of:"\"",with:"\"\"") + "\""
        }
    static func csv(_ entries:[HistoryItem]) -> String {
        return "\u{feff}时间,文件名,打印机,输出页数\r\n" + entries.map {
            [cell($0.time.ISO8601Format()),cell($0.name),cell($0.printer ?? ""),String($0.pages)].joined(separator:",")
        }.joined(separator:"\r\n")
    }
    private func export() {
        let panel = NSSavePanel()
        panel.nameFieldStringValue = "NightPrint.csv"
        panel.allowedContentTypes = [.commaSeparatedText]
        if panel.runModal() == .OK, let url = panel.url {
            do { try Self.csv(matches).write(to:url,atomically:true,encoding:.utf8) }
            catch { problem = error.localizedDescription }
        }
    }
    var body: some View {
        let rows = matches
        VStack(alignment:.leading,spacing:14) {
            HStack {
                Text("打印历史").font(.title.bold())
                Spacer()
                Button("导出 CSV",action:export).disabled(rows.isEmpty)
                Button("清空记录") { confirm = true }.disabled(history.records.isEmpty)
            }
            Text("最近 200 条提交记录 · 页数按提交的文档统计，不代表打印机实际出纸。").foregroundStyle(.secondary)
            HStack {
                Picker("时间",selection:$days) {
                    Text("全部时间").tag(0)
                    Text("近 7 天").tag(7)
                    Text("近 30 天").tag(30)
                }.frame(width:148)
                Picker("设备",selection:$printer) {
                    Text("全部打印机").tag("")
                    ForEach(Set(history.records.compactMap(\.printer)).sorted(),id:\.self) { Text($0).tag($0) }
                }.frame(width:250)
                Spacer()
                Toggle("为新批次保留重打参数和原件路径",isOn:$remember)
            }
            if let failure = history.failure { Text(failure).foregroundStyle(.red) }
            Table(rows) {
                TableColumn("文件名称",value:\.name)
                TableColumn("提交时间") { row in Text(row.time.formatted(date:.numeric,time:.shortened)) }.width(155)
                TableColumn("打印机") { row in Text(row.printer ?? "未记录") }
                TableColumn("输出页数") { row in Text("\(row.pages)") }.width(72)
                TableColumn("操作") { row in
                    if row.task != nil { Button("加载整批") { load = row }.buttonStyle(.link) }
                    else { Text("仅记录").foregroundStyle(.secondary) }
                }.width(85)
            }.overlay { if rows.isEmpty { Text("暂无匹配的记录").foregroundStyle(.secondary) } }
            Text("\(rows.count) 条记录 · 合计 \(rows.reduce(0) { $0 + $1.pages }) 页 · 仅普通批量打印支持保存重打参数")
        }.padding(22)
        .confirmationDialog("清空本机全部打印历史？",isPresented:$confirm,titleVisibility:.visible) {
            Button("清空全部",role:.destructive) { history.clear(); printer = "" }
        }
        .alert("加载历史任务？",isPresented:Binding(get:{ load != nil },set:{ if !$0 { load = nil } }),presenting:load) { row in
            Button("取消",role:.cancel) {}
            Button("加载整批") { if let task = row.task { restore(task) } }
        } message: { row in Text("将读取当前的原始文件并替换队列，不会自动打印。原件可能已变更，请核对内容。\n\(row.name)") }
        .modifier(ProblemAlert(message:$problem))
    }
}

struct WatchPage: View {
    @ObservedObject var watcher: FolderWatch
    var body: some View {
        VStack(alignment:.leading,spacing:16) {
            HStack {
                Text("文件夹监视").font(.title.bold())
                Spacer()
                if watcher.folder != nil { Button("停止监视") { watcher.stop() } }
                Button(watcher.folder == nil ? "选择监视文件夹…" : "更换文件夹…") { watcher.choose() }.buttonStyle(.borderedProminent)
            }
            Text("只处理开始监视后新增且写入稳定的文件。本次运行同时监视一个文件夹。").foregroundStyle(.secondary)
            GroupBox {
                HStack {
                    Image(systemName:"folder").font(.title2).foregroundStyle(Color.accentColor)
                    VStack(alignment:.leading) {
                        Text(watcher.folder?.path ?? "未开启监视").textSelection(.enabled)
                        Text(watcher.watchDescription).foregroundStyle(.secondary)
                    }
                    Spacer()
                    if let folder = watcher.folder { Button("在访达打开") { NSWorkspace.shared.open(folder) } }
                }.padding(10)
            }
            if !watcher.pending.isEmpty { WatchSelection(watcher:watcher) }
            List(watcher.pending,id:\.self) { url in ArrivalRow(watcher:watcher,url:url).padding(6) }
                .overlay { if watcher.pending.isEmpty { Text("暂无待处理的新文件").foregroundStyle(.secondary) } }
            Text("启用自动打印时，普通文件和单表工作簿将在 3 秒后提交。多工作表需要选表确认。").foregroundStyle(.secondary)
        }.padding(22).onAppear { if !watcher.pending.isEmpty { watcher.pause() } }
    }
}

struct InspectQueue: View {
    let files:[QueueFile]
    let query:String
    let locate:(UUID)->Void
    @Environment(\.dismiss) private var dismiss
    var body: some View {
        VStack(alignment:.leading,spacing:14) {
            Text("打印检查").font(.title2.bold())
            Text("检查选中的原文件和输出参数。提醒不会阻止打印，请在整批预览中确认。").foregroundStyle(.secondary)
            List(files.filter(\.included)) { file in
                let pages = try? QueueFile.pages(file.range,count:file.source.pageCount)
                let missing = !FileManager.default.isReadableFile(atPath:file.url.path)
                let hidden = !query.isEmpty && !file.name.localizedCaseInsensitiveContains(query)
                HStack {
                    VStack(alignment:.leading) {
                        Text(file.name).lineLimit(1)
                        Text("\(pages?.count ?? 0) 页 × \(file.copies) 份 · \(file.rotation)°").foregroundStyle(.secondary)
                    }
                    Spacer()
                    if pages == nil { Text("页码错误").foregroundStyle(.red) }
                    else if missing { Text("原件不可读").foregroundStyle(.orange) }
                    else if hidden { Text("搜索中隐藏").foregroundStyle(.orange) }
                    else { Text("就绪").foregroundStyle(.green) }
                    Button("定位") { locate(file.id); dismiss() }
                }
            }
            Button("返回") { dismiss() }.keyboardShortcut(.cancelAction)
        }.padding().frame(width:680,height:460)
    }
}

struct PrinterChooser: View {
    @Binding var selected: String
    @Environment(\.dismiss) private var dismiss
    @State private var printers = NSPrinter.printerNames.sorted()
    var body: some View {
        VStack(alignment:.leading,spacing:16) {
            HStack {
                Text("打印机管理").font(.title.bold())
                Spacer()
                Button("刷新") { printers = NSPrinter.printerNames.sorted() }
                Button("完成") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            Text("系统默认 · \(NSPrintInfo.shared.printer.name)").foregroundStyle(.secondary)
            List {
                Button("跟随系统默认") { selected = "" }
                ForEach(printers, id:\.self) { name in
                    HStack {
                        Label(name,systemImage:"printer")
                        Spacer()
                        Button(selected == name ? "已选用" : "选用") { selected = name }.disabled(selected == name)
                    }
                }
            }
            Text("设备选择作用于批量打印和排版工具。最终纸张、颜色和双面方式请在系统面板中核对。")
                .foregroundStyle(.secondary)
        }.frame(width:560,height:360).padding()
    }
}

struct BatchReview: View {
    let document: PDFDocument
    @State private var paired = true
    var body: some View {
        VStack {
            Picker("预览方式",selection:$paired) {
                Text("按双面配对").tag(true)
                Text("连续阅读").tag(false)
            }.pickerStyle(.segmented).frame(width:300)
            if paired {
                ScrollView {
                    LazyVGrid(columns:[GridItem(.adaptive(minimum:326),spacing:12)],spacing:12) {
                        ForEach(0..<((document.pageCount+1)/2),id:\.self) { sheet in
                            VStack(alignment:.leading) {
                                Text("第 \(sheet+1) 张").font(.headline)
                                HStack {
                                    PageTile(source:document,index:sheet*2,position:nil)
                                    if sheet*2+1 < document.pageCount {
                                        PageTile(source:document,index:sheet*2+1,position:nil)
                                    } else {
                                        Text("空白背面").foregroundStyle(.secondary).frame(maxWidth:.infinity)
                                    }
                                }
                            }.padding(10).background(Color(nsColor:.controlBackgroundColor),in:RoundedRectangle(cornerRadius:10))
                        }
                    }.padding()
                }
                Text("按双面打印顺序模拟正反面。实际单双面以系统打印面板为准。").foregroundStyle(.secondary)
            } else { DocumentPreview(document:document) }
        }.padding(.bottom,10)
    }
}
