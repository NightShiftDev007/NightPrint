import SwiftUI
import PDFKit
import UniformTypeIdentifiers

#if !NIGHTPRINT_QA
@main
struct NightPrintApp: App {
    @StateObject private var watcher = FolderWatch()
    @StateObject private var history = History()
    var body: some Scene {
        Window("NightPrint", id: "queue") {
            Workspace(watcher: watcher, history: history).frame(minWidth: 1000, minHeight: 575)
        }
        .defaultSize(width: 1160, height: 735)
        MenuBarExtra("NightPrint", systemImage: watcher.pending.isEmpty ? "printer" : "tray.full.fill") {
            TrayMenu(watcher: watcher, history: history)
        }.menuBarExtraStyle(.window)
    }
}
#endif

struct DocumentPreview: NSViewRepresentable {
    let document: PDFDocument
    func makeNSView(context: Context) -> PDFView {
        let view = PDFView()
        view.displayMode = .singlePageContinuous
        view.displaysPageBreaks = true
        view.autoScales = true
        return view
    }

    func updateNSView(_ view: PDFView, context: Context) {
        if view.document !== document {
            view.document = document
            view.autoScales = true
        }
    }
}

struct Workspace: View {
    @ObservedObject var watcher: FolderWatch
    let history: History
    @State private var section = Destination.queue
    @State private var librarySearch = ""
    @StateObject private var journal = EditJournal()
    @State private var rulesEditor = false
    @State private var invoices: PDFDocument?
    @State private var inspect = false
    @State private var printerSheet = false
    @State private var studio: StudioInput?
    @AppStorage("queuePrinter") private var printer = ""
    @AppStorage("keepTaskPaths") private var remember = false
    @State private var showOCR = false
    @State private var layout = LayoutMode.original
    @AppStorage("savePrintHistory") private var saveHistory = true
    @State private var query = ""
    @FocusState private var searchFocus: Bool
    @AppStorage("darkMode") private var darkMode: Bool?
    @Environment(\.colorScheme) private var systemScheme
    @State private var files = [QueueFile]()
    @State private var selected: UUID?
    @State private var message: String?
    @State private var preview: PDFDocument?
    @State private var confirmClear = false
    @State private var dropping = false
    @State private var importing = false
    @State private var showSettings = !UserDefaults.standard.bool(forKey: "setupDone")
    @State private var showCard = false
    @State private var sheets: QueueFile?
    @State private var toolbox: ToolboxInput?
    @State private var picking: QueueFile?
    @State private var waiting = [URL]()
    @State private var removed: (file: QueueFile, index: Int)?

    private var canImport: Bool {
        !importing && !waiting.isEmpty && preview == nil && toolbox == nil && picking == nil
            && invoices == nil && studio == nil && !rulesEditor && !inspect && !printerSheet && !showOCR && !confirmClear && message == nil
            && !showSettings && !showCard && sheets == nil
    }

    private var selectedFile: QueueFile? {
        files.first { $0.id == selected }
    }

    private func add(_ urls: [URL]) {
        waiting.append(contentsOf: urls.filter(\.isFileURL))
    }

    private func drainImports() {
        guard canImport else { return }
        navigate(.queue)
        let urls = waiting
        waiting.removeAll()
        importing = true
        query = ""
        Task { @MainActor in
            defer { importing = false }
            await enqueue(urls)
        }
    }

    @MainActor private func enqueue(_ urls: [URL]) async {
        var errors = [String]()
        var skipOffice = false
        var rules = [MatchRule]()
        do { rules = try MatchRule.read() } catch { errors.append("自动规则读取失败，按原参数添加。") }
        for url in expandFolders(urls) {
            let resolved = url.standardizedFileURL.resolvingSymlinksInPath()
            if let existing = files.first(where: { $0.url == resolved }) {
                selected = existing.id
                continue
            }
            if isOfficeSource(resolved) && !Office.available {
                if skipOffice { continue }
                guard await OfficeSetup.shared.ensure() else {
                    skipOffice = true
                    continue
                }
            }
            do {
                var item = try await QueueFile.read(resolved)
                MatchRule.apply(rules,to:&item)
                files.append(item)
                selected = item.id
                await Task.yield()
            } catch { errors.append("\(url.lastPathComponent) · \(error.localizedDescription)") }
        }
        if !errors.isEmpty {
            message = errors.prefix(5).joined(separator: "\n") + (errors.count > 5 ? "\n另有 \(errors.count - 5) 个文件无法添加。" : "")
        }
    }

    private func chooseFiles(folder: Bool = false) {
        let panel = NSOpenPanel()
        panel.allowsMultipleSelection = true
        panel.canChooseDirectories = folder
        panel.canChooseFiles = !folder
        if !folder {
            panel.allowedContentTypes = [.pdf, .png, .jpeg, .heic, .plainText, .rtf] +
                Office.extensions.compactMap { UTType(filenameExtension: $0) }
        }
        panel.prompt = "添加到队列"
        if panel.runModal() == .OK { add(panel.urls) }
    }

    private func move(_ id: UUID, _ delta: Int) {
        guard let index = files.firstIndex(where: { $0.id == id }), files.indices.contains(index + delta) else { return }
        files.swapAt(index, index + delta)
        selected = id
    }

    private func remove(_ id: UUID) {
        guard let index = files.firstIndex(where: { $0.id == id }) else { return }
        removed = (files.remove(at: index), index)
        if selected == id { selected = files.isEmpty ? nil : files[min(index, files.count - 1)].id }
        if files.isEmpty { query = "" }
    }

    private func undoRemove() {
        guard let removed else { return }
        if let existing = files.first(where: { $0.url == removed.file.url }) {
            selected = existing.id
        } else {
            files.insert(removed.file, at: min(files.count, removed.index))
            selected = removed.file.id
        }
        query = ""
        self.removed = nil
    }

    private func perform(_ work: () throws -> Void) {
        do { try work() } catch { message = error.localizedDescription }
    }

    private func save(_ document: PDFDocument) throws {
        let panel = NSSavePanel()
        panel.directoryURL = LocalData.outputs
        panel.allowedContentTypes = [.pdf]
        panel.nameFieldStringValue = "NightPrint.pdf"
        panel.prompt = "导出"
        if panel.runModal() == .OK, let url = panel.url {
            try exportPDF(document, to: url, sources: files.map(\.url))
            NSWorkspace.shared.activateFileViewerSelecting([url])
        }
    }

    private func exportFiles() throws {
        let batch = try PrintBatch(files)
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.canCreateDirectories = true
        panel.prompt = "分别导出"
        panel.message = "将在新文件夹内生成 \(batch.entries.count) 份 PDF。每个文件独立排版，保留选页、旋转和份数。"
        guard panel.runModal() == .OK, let parent = panel.url else { return }
        let folder = try batch.exportSeparately(into: parent, layout: layout)
        NSWorkspace.shared.open(folder)
    }

    private func applyEdit(_ state:EditState?) {
        guard let state else { return }
        files = state.files
        layout = state.layout
        if !files.contains(where:{ $0.id == selected }) { selected = files.first?.id }
        query = ""
        removed = nil
    }

    private func navigate(_ tab: Destination) {
        librarySearch = ""
        section = tab
    }

    private func launch(_ tool: StudioTool) {
        perform {
            switch tool {
            case .proof: try openToolbox(.proof)
            case .resume: try openToolbox(.resume)
            case .duplex: try openToolbox(.duplex)
            case .invoice: invoices = try PrintBatch(files).compose()
            case .printer: printerSheet = true
            case .usage: navigate(.history)
            case .settings: showSettings = true
            case .card: showCard = true
            case .ocr:
                guard selectedFile != nil else { throw PrintIssue("请先在队列中选择原件。") }
                showOCR = true
            case .check:
                guard files.contains(where: { $0.included }) else { throw PrintIssue("请先勾选文件。") }
                inspect = true
            case .preview: preview = try layout.render(PrintBatch(files).compose())
            case .export: try save(layout.render(PrintBatch(files).compose()))
            case .separate: try exportFiles()
            case .calibration: studio = try StudioInput(tool,batch:nil)
            default: studio = try StudioInput(tool,batch:PrintBatch(files))
            }
        }
    }

    private func reloadBatch(_ task: TaskFile) {
        importing = true
        Task { @MainActor in
            defer { importing = false }
            do {
                let restored = try await TaskFile.restore(task)
                files = restored.0
                layout = restored.1
                selected = files.first?.id
                query = ""
                removed = nil
                navigate(.queue)
            } catch is CancellationError {} catch { message = error.localizedDescription }
        }
    }

    private func openToolbox(_ mode: OutputPlan.Mode) throws {
        let batch = try PrintBatch(files)
        let hidden = batch.entries.filter { !query.isEmpty && !$0.file.name.localizedCaseInsensitiveContains(query) }
        toolbox = ToolboxInput(document: try layout.render(batch.compose()), layout: layout,
                               fileCount: batch.entries.count, hiddenCount: hidden.count, initial: mode)
    }

    @discardableResult private func submit(_ pdf: PDFDocument, mode: String = "") throws -> Bool {
        let exact = [StudioTool.photo, .size, .calibration].contains { $0.rawValue == mode }
        let job = try printOperation(for: pdf, actualSize: exact)
        if !printer.isEmpty {
            guard let device = NSPrinter(name:printer) else { throw PrintIssue("打印机不可用，请重新选择。") }
            job.printInfo.printer = device
        }
        guard job.run() else { return false }
        journal.reset(EditState(files:files,layout:layout))
        if saveHistory {
            let names = files.filter { $0.included }.map(\.name)
            let name = names.count == 1 ? names[0] : "\(names.first ?? "NightPrint") 等 \(names.count) 个文件"
            let task = remember && mode.isEmpty ? TaskFile.capture(files.filter(\.included), layout:layout) : nil
            let title = mode == StudioTool.calibration.rawValue ? mode : (mode.isEmpty ? name : "\(mode) · \(name)")
            history.add(title, pages:pdf.pageCount, printer:job.printInfo.printer.name, task:task)
        }
        return true
    }

    @ViewBuilder private func actions(_ document: @escaping () throws -> PDFDocument) -> some View {
        Button { perform { try save(document()) } } label: {
            Label("导出 PDF", systemImage: "square.and.arrow.up")
        }.keyboardShortcut("s")
        Button {
            perform { _ = try submit(document()) }
        } label: {
            Label("打印…", systemImage: "printer.fill")
        }.buttonStyle(.borderedProminent).keyboardShortcut("p")
    }

    private func fileMenu(_ file: Binding<QueueFile>) -> some View {
        let item = file.wrappedValue
        return Menu {
            Button("全部页") { file.range.wrappedValue = "" }
            Button("只打奇数页") { file.range.wrappedValue = stride(from: 1, through: item.source.pageCount, by: 2).map(String.init).joined(separator: ",") }
            Button("只打偶数页") { file.range.wrappedValue = stride(from: 2, through: item.source.pageCount, by: 2).map(String.init).joined(separator: ",") }
                .disabled(item.source.pageCount < 2)
            Button("倒序打印选页") {
                perform {
                    let pages = try QueueFile.pages(item.range, count: item.source.pageCount)
                    file.range.wrappedValue = pages.reversed().map { String($0 + 1) }.joined(separator: ",")
                }
            }
            Divider()
            Button("顺时针旋转 90°") { file.rotation.wrappedValue = (item.rotation + 90) % 360 }
            Button("恢复原方向") { file.rotation.wrappedValue = 0 }
            Divider()
            Button("在访达中显示") { NSWorkspace.shared.activateFileViewerSelecting([item.url]) }
        } label: {
            if item.rotation == 0 { Image(systemName: "ellipsis.circle") }
            else { Text("\(item.rotation)°") }
        }.fixedSize().help("选页和旋转 · 在整批预览中核对")
    }

    private func row(_ file: Binding<QueueFile>) -> some View {
        let item = file.wrappedValue
        let valid = (try? QueueFile.pages(item.range, count: item.source.pageCount)) != nil
        return HStack(spacing: 7) {
            Toggle("打印 \(item.name)", isOn: file.included).labelsHidden()
            FileBadge(file: item)
            VStack(alignment: .leading, spacing: 3) {
                Text(item.name).fontWeight(item.id == selected ? .semibold : .regular)
                    .lineLimit(1).truncationMode(.middle).help(item.url.path)
                if let book = item.workbook {
                    Button("工作表 \(book.chosen.count)/\(book.names.count)") { sheets = item }
                        .buttonStyle(.link).font(.caption).help(book.chosen.joined(separator: "、"))
                }
            }.frame(maxWidth: .infinity, alignment: .leading)
            Button("\(item.source.pageCount)") { picking = item }.buttonStyle(.link)
                .frame(width: 40).help("通过缩略图选页")
            TextField("全部", text: file.range)
                .textFieldStyle(.roundedBorder).frame(width: 78)
                .help("留空打印全部页，按输入顺序打印，例如 1,3-5")
            Stepper("\(item.copies)", value: file.copies, in: 1...99).frame(width: 51)
            Text(valid ? (item.included ? "就绪" : "跳过") : "页码错误")
                .font(.caption).foregroundStyle(valid ? (item.included ? Color.green : Color.secondary) : Color.orange)
                .frame(width: 50)
            HStack(spacing: 6) {
                fileMenu(file)
                Button { move(item.id, -1) } label: { Image(systemName: "arrow.up") }
                    .disabled(files.first?.id == item.id).help("上移")
                Button { move(item.id, 1) } label: { Image(systemName: "arrow.down") }
                    .disabled(files.last?.id == item.id).help("下移")
                Button { remove(item.id) } label: { Image(systemName: "trash") }.help("移出队列")
            }.buttonStyle(.plain).frame(width: 102)
        }
        .padding(.horizontal, 12).frame(height: 53)
        .background(item.id == selected ? Color.accentColor.opacity(0.12) : Color.clear)
        .overlay(alignment: .leading) { if item.id == selected { Capsule().fill(Color.accentColor).frame(width: 3).padding(.vertical, 5) } }
        .contentShape(Rectangle()).onTapGesture { selected = item.id }
    }

    private var columns: some View {
        HStack(spacing: 7) {
            Toggle("全选", isOn: Binding(get: { files.allSatisfy { $0.included } }, set: { checked in
                for i in files.indices { files[i].included = checked }
            })).labelsHidden()
            Text("文件名称").frame(maxWidth: .infinity, alignment: .leading)
            Text("页数").frame(width: 40)
            Text("页码范围").frame(width: 78)
            Text("份数").frame(width: 51)
            Text("状态").frame(width: 50)
            Text("操作").frame(width: 102)
        }.font(.caption).foregroundStyle(.secondary).padding(.horizontal, 12).padding(.vertical, 8)
    }

    private var queue: some View {
        VStack(spacing: 0) {
            HStack {
                Text("文件队列").font(.headline)
                Text("\(files.count)").monospacedDigit().foregroundStyle(.secondary)
                Spacer()
                Menu {
                    Button("按文件名搜索") { searchFocus = true }
                    Button("粘贴访达中的文件") {
                        let urls = NSPasteboard.general.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL]
                        if let urls, !urls.isEmpty { add(urls) }
                        else { message = "请先在访达中复制文件或文件夹。" }
                    }
                    Button("全部勾选") { for i in files.indices { files[i].included = true } }
                    Button("全部取消") { for i in files.indices { files[i].included = false } }
                    Button("按文件名排序") { files.sort { $0.name.localizedStandardCompare($1.name) == .orderedAscending } }
                    Button("倒序排列") { files.reverse() }
                    Divider()
                    Button("分别导出 PDF…") { perform { try exportFiles() } }
                        .disabled(!files.contains { $0.included })
                    Button("保存队列…") { perform { try TaskFile.save(files, layout: layout) } }.disabled(files.isEmpty)
                    Button("打开队列…") {
                        guard let url = TaskFile.choose() else { return }
                        importing = true
                        Task { @MainActor in
                            defer { importing = false }
                            do {
                                let task = try await TaskFile.open(url)
                                removed = nil
                                files = task.0
                                selected = files.first?.id
                                layout = task.1
                                query = ""
                            } catch is CancellationError { return }
                            catch { message = error.localizedDescription }
                        }
                    }
                } label: { Image(systemName: "ellipsis.circle") }.fixedSize().help("队列工具")
                Button("清空") { confirmClear = true }.disabled(files.isEmpty)
                Button { chooseFiles() } label: { Label("添加文件", systemImage: "plus") }.keyboardShortcut("o")
                Button { chooseFiles(folder: true) } label: { Label("添加文件夹", systemImage: "folder.badge.plus") }
            }.padding()
            Divider()
            HStack(spacing:15) {
                Button("按类型排序") { files.sort { $0.url.pathExtension == $1.url.pathExtension ? $0.name.localizedStandardCompare($1.name) == .orderedAscending : $0.url.pathExtension < $1.url.pathExtension } }.help("按格式、文件名排序")
                Button("自动规则") { rulesEditor = true }
                Button("整批预览") { launch(.preview) }
                Button("打印检查") { launch(.check) }
                Button("证件打印") { launch(.card) }
                Spacer()
                Button { applyEdit(journal.undo()) } label: { Image(systemName:"arrow.uturn.backward") }.disabled(journal.past.isEmpty).help("撤销")
                Button { applyEdit(journal.redo()) } label: { Image(systemName:"arrow.uturn.forward") }.disabled(journal.future.isEmpty).help("重做")
            }.buttonStyle(.borderless).padding(.horizontal).padding(.vertical,9)
            Divider()
            if let removed {
                HStack {
                    Text("已移出 \(removed.file.name)").lineLimit(1).truncationMode(.middle)
                    Spacer()
                    Button("撤销移除") { undoRemove() }
                }
                .padding(10)
                .background(Color.accentColor.opacity(0.07))
                .task(id: removed.file.id) {
                    do { try await Task.sleep(nanoseconds: 10_000_000_000) } catch { return }
                    if self.removed?.file.id == removed.file.id { self.removed = nil }
                }
            }
            if files.isEmpty {
                VStack(spacing: 14) {
                    Image(systemName: "tray.and.arrow.down").font(.system(size: 38)).foregroundStyle(Color.accentColor)
                    Text("将文件拖到这里").font(.title3.bold())
                    Text("PDF、图片、文本或文件夹").foregroundStyle(.secondary)
                    Text(Office.available ? "LibreOffice 已就绪，可添加 Office 文档" : "首次添加 Office 文档时可一键安装 LibreOffice")
                        .font(.caption).foregroundStyle(.secondary)
                    Button("选择文件…") { chooseFiles() }
                }.frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                columns
                Divider()
                ScrollView {
                    LazyVStack(spacing: 0) {
                        ForEach($files) { file in
                            if query.isEmpty || file.wrappedValue.name.localizedCaseInsensitiveContains(query) { row(file); Divider() }
                        }
                    }
                }
            }
        }
        .frame(minWidth: 542, idealWidth: 668)
    }

    private var detail: some View {
        VStack(spacing: 0) {
            HStack {
                Text("原件预览").font(.headline)
                Spacer()
                Button("离线 OCR") { showOCR = true }.disabled(selectedFile == nil)
            }.padding()
            Divider()
            if let file = selectedFile {
                PreviewPane(file:file, select:{ picking = file }, rotate:{
                    if let i = files.firstIndex(where:{ $0.id == file.id }) { files[i].rotation = (files[i].rotation+90)%360 }
                }).id(ObjectIdentifier(file.source))
            } else {
                Text("添加文件后，在这里查看原件").foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }.frame(minWidth: 355)
    }

    private var footer: some View {
        let plan = Result { try PrintBatch(files) }
        return HStack(spacing: 14) {
            Button { printerSheet = true } label: {
                Label(printer.isEmpty ? "系统打印机" : printer,systemImage:"printer").lineLimit(1).truncationMode(.middle)
            }.frame(maxWidth:155)
            switch plan {
            case .success(let batch):
                let hidden = batch.entries.filter { !query.isEmpty && !$0.file.name.localizedCaseInsensitiveContains(query) }.count
                Text("已选 \(batch.entries.count) 个文件 · 输出 \(layout.outputCount(batch.pageCount)) 页").fontWeight(.medium).monospacedDigit()
                if hidden > 0 { Text("含隐藏的 \(hidden) 项").foregroundStyle(.orange) }
                Spacer()
                Picker("排版", selection: $layout) {
                    ForEach(LayoutMode.allCases, id: \.self) { item in Text(item.rawValue).tag(item) }
                }.fixedSize()
                Button("整批预览") { perform { preview = try layout.render(batch.compose()) } }
                actions { try layout.render(batch.compose()) }
            case .failure(let error):
                Text(files.isEmpty ? "添加文件后可预览、导出或打印" : error.localizedDescription)
                    .foregroundStyle(files.contains(where: { $0.included }) ? Color.orange : Color.secondary)
                Spacer()
                Button("整批预览") {}.disabled(true)
                Button("导出 PDF") {}.disabled(true)
                Button("打印…") {}.disabled(true)
            }
        }.padding()
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 14) {
                Image(nsImage: NSApp.applicationIconImage).resizable().frame(width: 28, height: 28)
                Text("NightPrint").font(.headline)
                Divider().frame(height: 20)
                ForEach(Destination.allCases,id:\.self) { tab in
                    Button(tab.rawValue) { navigate(tab) }
                        .fontWeight(section == tab ? .bold : .regular)
                        .foregroundStyle(section == tab ? Color.accentColor : Color.primary)
                        .overlay(alignment:.bottom) {
                            if section == tab { Capsule().fill(Color.accentColor).frame(height:3).offset(y:7) }
                        }.testPoint(section == tab ? "active-"+tab.rawValue : tab.rawValue)
                }
                Spacer()
                TextField(section == .queue ? "搜索队列中的文件" : "搜索工具或记录", text: section == .queue ? $query : $librarySearch)
                    .disabled(section != .queue && section != .tools && section != .history).textFieldStyle(.roundedBorder)
                    .focused($searchFocus).frame(minWidth: 110, maxWidth: 210)
                    .help("⌘F 搜索。隐藏的勾选文件仍计入整批。")
                Button { darkMode = !(darkMode ?? (systemScheme == .dark)) } label: {
                    Image(systemName: (darkMode ?? (systemScheme == .dark)) ? "sun.max" : "moon")
                }.help("切换外观")
                if importing {
                    ProgressView().controlSize(.small)
                    Text("正在读取文件…")
                }
                Button { MainWindowHook.shared.window?.orderOut(nil) } label: { Image(systemName: "menubar.arrow.up.rectangle") }
                    .help("收起到菜单栏")
                Button { showSettings = true } label: { Image(systemName: "gearshape") }
                    .keyboardShortcut(",").help("NightPrint 设置")
            }.buttonStyle(.plain).padding(.horizontal).padding(.vertical, 14)
            switch section {
            case .tools:
                ToolGallery(query:librarySearch,count:files.filter(\.included).count,add:{ chooseFiles() },back:{ navigate(.queue) },open:launch)
            case .templates:
                Templates(back:{ navigate(.queue) }, layout:layout,copies:files.first(where:{ $0.included })?.copies ?? 1) { preset in
                    layout = preset.mode
                    for i in files.indices where files[i].included { files[i].copies = preset.copies }
                    navigate(.queue)
                }
            case .history: HistoryView(history:history,query:librarySearch,restore:reloadBatch)
            case .watch: WatchPage(watcher:watcher)
            case .queue:
                batchWorkspace
            }
        }
        .background(Color(nsColor:.windowBackgroundColor))
        .background(WindowLink())
        .onChange(of:EditState(files:files,layout:layout)) { state in
            if !importing { journal.save(state) }
        }
        .onChange(of:importing) { busy in
            if !busy { journal.save(EditState(files:files,layout:layout)) }
        }
        .sheet(isPresented:$rulesEditor) { RulesEditor(files:$files) }
        .background(Button("搜索") { searchFocus = true }.keyboardShortcut("f").hidden())
        .preferredColorScheme(darkMode.map { $0 ? .dark : .light })
        .disabled(importing)
        .overlay(RoundedRectangle(cornerRadius: 10).stroke(dropping ? Color.accentColor : .clear, lineWidth: 4).allowsHitTesting(false))
        .dropDestination(for: URL.self) { urls, _ in
            guard !urls.isEmpty, preview == nil, !importing else { return false }
            add(urls)
            return true
        } isTargeted: { dropping = $0 }
        .onOpenURL { url in add([url]) }
        .onReceive(NotificationCenter.default.publisher(for: .officeReady)) { _ in
            watcher.retryOffice()
        }
        .onAppear {
            watcher.history = history
            watcher.showMain = {
                NSApp.activate(ignoringOtherApps: true)
                MainWindowHook.shared.window?.makeKeyAndOrderFront(nil)
            }
            watcher.send = { document, name, automatic in
                let job = try printOperation(for: document)
                if !name.isEmpty {
                    guard NSPrinter.printerNames.contains(name), let device = NSPrinter(name: name) else {
                        throw PrintIssue("所选打印机已不可用，请重新选择。")
                    }
                    job.printInfo.printer = device
                } else if automatic { throw PrintIssue("请先选择打印机。") }
                job.showsPrintPanel = !automatic
                return job.run()
            }
        }
        .task(id: watcher.delivery.map(\.id)) {
            guard !watcher.delivery.isEmpty else { return }
            query = ""
            navigate(.queue)
            for file in watcher.delivery {
                if let existing = files.firstIndex(where: { $0.url == file.url }) {
                    files[existing] = file
                } else { files.append(file) }
                selected = file.id
            }
            watcher.delivery.removeAll()
        }
        .task(id: canImport) {
            guard canImport else { return }
            // 访达多选时会逐个交付 URL。先合并同批请求，当前导入完成后再处理后续请求。
            do { try await Task.sleep(nanoseconds: 100_000_000) } catch { return }
            drainImports()
        }
        .onChange(of: watcher.failure) { failure in if let failure { message = failure } }
        .sheet(isPresented: $showSettings) {
            PreferencesView(history: history, first: !UserDefaults.standard.bool(forKey: "setupDone"))
        }
        .sheet(isPresented: $showCard) { CardStudio(history: history, sources: files.map(\.url)) }
        .sheet(item: $sheets) { item in
            SheetPicker(file: item) { updated in
                if let i = files.firstIndex(where: { $0.id == updated.id }) { files[i] = updated; selected = updated.id }
            }
        }
        .sheet(item: $toolbox) { input in
            ToolboxView(input: input, save: save, submit: submit)
        }
        .sheet(item: $picking) { item in
            PagePicker(item: item) { range in
                if let index = files.firstIndex(where: { $0.id == item.id }) {
                    files[index].range = range
                    selected = item.id
                }
            }
        }
        .sheet(isPresented:Binding(get:{invoices != nil},set:{if !$0 {invoices = nil}})) {
            if let invoices { InvoiceView(document:invoices,save:save) { pdf in _ = try submit(pdf,mode:"发票打印") } }
        }
        .sheet(isPresented:$printerSheet) {
            PrinterChooser(selected:$printer)
        }
        .sheet(isPresented:$inspect) {
            InspectQueue(files:files,query:query) { id in selected = id; query = ""; navigate(.queue) }
        }
        .sheet(item:$studio) { item in
            StudioView(input:item,save:save) { pdf in _ = try submit(pdf,mode:item.tool.rawValue) }
        }
        .sheet(isPresented: $showOCR) {
            if let file = selectedFile { OCRView(document: file.source, sources: files.map(\.url)) }
        }
        .confirmationDialog("清空队列？原文件将保留。", isPresented: $confirmClear, titleVisibility: .visible) {
            Button("清空队列", role: .destructive) { files.removeAll(); selected = nil; removed = nil; query = "" }
            Button("取消", role: .cancel) {}
        }
        .sheet(isPresented: Binding(get: { preview != nil }, set: { if !$0 { preview = nil } })) {
            if let document = preview {
                VStack(spacing: 0) {
                    HStack(spacing: 12) {
                        Button("返回队列") { preview = nil }.keyboardShortcut(.cancelAction)
                        Text("整批预览 · \(document.pageCount) 页").font(.headline)
                        Spacer()
                        actions { document }
                    }.padding()
                    BatchReview(document:document)
                }.frame(minWidth: 760, minHeight: 520)
                .modifier(ProblemAlert(message: $message))
            }
        }
        .modifier(ProblemAlert(message: Binding(get: { preview == nil ? message : nil }, set: { message = $0 })))
    }

    private var batchWorkspace: some View {
        VStack(spacing:0) {
            Dashboard(files: files, layout: layout)
            Divider()
            if !watcher.pending.isEmpty {
                WatchSelection(watcher: watcher)
                Divider()
            }
            HSplitView {
                queue.background(Color(nsColor: .controlBackgroundColor)).clipShape(RoundedRectangle(cornerRadius: 10))
                detail.background(Color(nsColor: .controlBackgroundColor)).clipShape(RoundedRectangle(cornerRadius: 10))
            }.padding(.horizontal, 12).padding(.bottom, 8)
            Divider()
            footer
        }
    }
}

struct ProblemAlert: ViewModifier {
    @Binding var message: String?
    func body(content: Content) -> some View {
        content.alert("NightPrint", isPresented: Binding(get: { message != nil }, set: { if !$0 { message = nil } })) {
            Button("好") { message = nil }
        } message: { Text(message ?? "") }
    }
}
