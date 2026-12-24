import SwiftUI
import AppKit
import PDFKit

final class FolderWatch: ObservableObject {
    struct Stamp: Equatable {
        let size: Int
        let modified: Date
    }
    @Published private(set) var folder: URL?
    @Published private(set) var pending: [URL] = []
    @Published var selected = Set<URL>()
    @Published private(set) var pageCounts = [URL: Int]()
    @Published var delivery = [QueueFile]()
    @Published private(set) var items = [URL: QueueFile]()
    @Published private(set) var loading = Set<URL>()
    @Published private(set) var issues = [URL: String]()
    @Published private(set) var choices = [URL: Set<String>]()
    @Published private(set) var seconds: Int?
    @Published var printer = ""
    @Published private(set) var submitting = false
    private var tickets = [URL: UUID]()
    private var countdown: Timer?
    private var interrupted = false
    var watchDescription: String {
        guard folder != nil else { return "可监视 PDF、图片、文本和表格" }
        return (printer.isEmpty ? "系统打印面板" : printer) + (automatic && !printer.isEmpty ? " · 自动打印" : " · 手动确认")
    }
    private var automatic = false
    private var waitingForFiles = false
    private var panel: NSPanel?
    private var deadline: TimeInterval = 0
    var showMain: (() -> Void)?
    var send: ((PDFDocument, String, Bool) throws -> Bool)?
    var history: History?
    var popupVisible: Bool { panel?.isVisible == true }
    var eligible: Bool {
        !chosen.isEmpty && chosen.allSatisfy {
            items[$0] != nil && !loading.contains($0) && issues[$0] == nil && choices[$0]?.isEmpty != true
        }
    }
    @Published var failure: String?
    private var known = Set<URL>()
    private var previous = [URL: Stamp]()
    private var timer: Timer?

    func choose() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.prompt = "开始监视"
        let printers = NSPrinter.printerNames.sorted()
        let device = NSPopUpButton(frame: .zero)
        device.addItems(withTitles: printers)
        if let name = NSPrintInfo.shared.printer.name as String?, printers.contains(name) { device.selectItem(withTitle: name) }
        let automatic = NSButton(checkboxWithTitle: "3 秒后自动打印到所选打印机", target: nil, action: nil)
        automatic.state = printers.isEmpty ? .off : .on
        automatic.isEnabled = !printers.isEmpty
        let box = NSStackView(views: [device, automatic])
        box.orientation = .vertical
        box.alignment = .leading
        panel.accessoryView = box
        panel.isAccessoryViewDisclosed = true
        panel.message = "仅选择可信文件夹。新 PDF、图片、文本和单表工作簿可自动打印。多工作表必须选表确认。"
        guard panel.runModal() == .OK, let url = panel.url else { return }
        start(url, printer: device.titleOfSelectedItem ?? "", auto: automatic.state == .on)
    }

    func start(_ url: URL, printer: String = "", auto: Bool = false) {
        stop()
        do {
            known = Set(try snapshot(url).keys)
            folder = url
            self.printer = printer
            automatic = auto && !printer.isEmpty
            timer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in self?.scan() }
        } catch { failure = error.localizedDescription }
    }

    private func snapshot(_ url: URL) throws -> [URL: Stamp] {
        let keys: Set<URLResourceKey> = [.fileSizeKey, .contentModificationDateKey, .isRegularFileKey, .isSymbolicLinkKey]
        let files = try FileManager.default.contentsOfDirectory(at: url, includingPropertiesForKeys: Array(keys), options: .skipsHiddenFiles)
        var result = [URL: Stamp]()
        for file in files where printSource(file) || (Office.spreadsheets.contains(file.pathExtension.lowercased()) && isOfficeSource(file)) {
            guard let info = try? file.resourceValues(forKeys: keys), let size = info.fileSize,
                  let modified = info.contentModificationDate else { continue }
            result[file] = Stamp(size: size, modified: modified)
        }
        return result
    }

    func scan() {
        guard let folder, !submitting else { return }
        do {
            let now = try snapshot(folder)
            known.formIntersection(now.keys)
            let changed = pending.filter { now[$0] != previous[$0] }
            if !changed.isEmpty {
                pause()
                known.subtract(changed)
                finish(changed)
            }
            let ready = now.keys.filter { !known.contains($0) && now[$0] == previous[$0] && (now[$0]?.size ?? 0) > 0 }
                .sorted { $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedAscending }
            previous = now
            known.formUnion(ready)
            waitingForFiles = now.keys.contains { !known.contains($0) && (now[$0]?.size ?? 0) > 0 }
            if waitingForFiles { cancelClock() }
            if !ready.isEmpty {
                cancelClock()
                if pending.isEmpty { interrupted = !changed.isEmpty; failure = nil }
                pending.append(contentsOf: ready)
                selected.formUnion(ready)
                for url in ready {
                    if isOfficeSource(url) { loadSheet(url, sheets: nil) }
                    else {
                        do { accept(try QueueFile(url), for: url) }
                        catch { issues[url] = error.localizedDescription; pause() }
                    }
                }
                present()
            }
            arm()
        } catch {
            stop()
            failure = "监视已停止 · \(error.localizedDescription)"
        }
    }

    private func accept(_ item: QueueFile, for url: URL) {
        items[url] = item
        pageCounts[url] = item.source.pageCount
        if let book = item.workbook, choices[url] == nil {
            choices[url] = book.names.count > 1 ? [] : Set(book.chosen)
            if book.names.count > 1 { pause() }
        }
    }

    private func loadSheet(_ url: URL, sheets: [String]?) {
        guard Office.available else {
            issues[url] = "需要 LibreOffice 才能读取此表格。"
            pause()
            return
        }
        let ticket = UUID()
        tickets[url] = ticket
        loading.insert(url)
        issues[url] = nil
        Task { @MainActor [weak self] in
            do {
                let item = try await QueueFile.read(url, sheets: sheets)
                guard let self, self.tickets[url] == ticket else { return }
                self.accept(item, for: url)
                self.loading.remove(url)
                self.arm()
            } catch {
                guard let self, self.tickets[url] == ticket else { return }
                self.issues[url] = error.localizedDescription
                self.loading.remove(url)
                self.pause()
            }
        }
    }

    var requiresOffice: Bool {
        pending.contains { isOfficeSource($0) && items[$0] == nil && !loading.contains($0) && issues[$0] != nil }
    }

    func retryOffice() {
        guard Office.available, requiresOffice else { return }
        pause()
        for url in pending where isOfficeSource(url) && items[url] == nil && !loading.contains(url) {
            loadSheet(url, sheets: nil)
        }
    }

    func toggleSheet(_ name: String, file: URL, checked: Bool) {
        pause()
        var set = choices[file] ?? []
        if checked { set.insert(name) } else { set.remove(name) }
        choices[file] = set
        if !set.isEmpty { loadSheet(file, sheets: Array(set)) }
        else { tickets[file] = nil; loading.remove(file) }
    }

    var chosen: [URL] { pending.filter { selected.contains($0) } }

    var summary: String {
        let counts = chosen.compactMap { pageCounts[$0] }
        let total = eligible || selected.isEmpty ? "\(counts.reduce(0, +)) 页" : "待核对"
        return "已选 \(selected.count)/\(pending.count) · \(total)"
    }

    func prepare(_ urls: [URL]) throws -> PrintBatch {
        guard let folder, !urls.isEmpty else { throw PrintIssue("请先选择新增文件。") }
        let current = try snapshot(folder)
        let files = try urls.map { url -> QueueFile in
            guard pending.contains(url), current[url] != nil, current[url] == previous[url] else {
                throw PrintIssue("\(url.lastPathComponent) 已变动，请重新核对后再打印。")
            }
            guard let item = items[url], issues[url] == nil, !loading.contains(url), choices[url]?.isEmpty != true else {
                throw PrintIssue("请先完成工作表选择并等待排版。")
            }
            return item
        }
        return try PrintBatch(files)
    }

    private func cancelClock() {
        countdown?.invalidate()
        countdown = nil
        seconds = nil
    }

    func pause() {
        interrupted = true
        cancelClock()
    }

    private func arm() {
        guard automatic, !interrupted, !waitingForFiles, eligible, pending.count == chosen.count,
              seconds == nil, popupVisible, !submitting, !printer.isEmpty else { return }
        deadline = ProcessInfo.processInfo.systemUptime + 3
        seconds = 3
        countdown = Timer.scheduledTimer(withTimeInterval: 0.2, repeats: true) { [weak self] _ in
            self?.tick()
        }
    }

    func tick() {
        guard seconds != nil else { return }
        let left = deadline - ProcessInfo.processInfo.systemUptime
        guard popupVisible, panel?.occlusionState.contains(.visible) == true, left > -1, NSApp.modalWindow == nil else {
            pause()
            return
        }
        if left > 0 { seconds = Int(ceil(left)); return }
        submit(auto: true)
    }

    func submit(auto: Bool = false) {
        guard !submitting, eligible else { return }
        if auto {
            guard automatic, !interrupted, seconds != nil, let folder else { return }
            // 到点再扫描一次，防止后写入的工作簿与前一批分开提交。
            guard let current = try? snapshot(folder), current == previous else { pause(); scan(); return }
        }
        pause()
        let urls = chosen
        submitting = true
        defer { submitting = false }
        do {
            let document = try prepare(urls).compose()
            guard let send else { throw PrintIssue("打印服务未就绪。") }
            guard try send(document, printer, auto) else { return }
            if UserDefaults.standard.object(forKey: "savePrintHistory") as? Bool ?? true {
                history?.add("监视文件夹 · \(urls.first?.lastPathComponent ?? "")（\(urls.count) 个文件）", pages: document.pageCount)
            }
            finish(urls)
        } catch { failure = error.localizedDescription }
    }

    func transfer() {
        pause()
        let urls = chosen
        do {
            delivery += try prepare(urls).entries.map(\.file)
            finish(urls)
            showMain?()
        } catch { failure = error.localizedDescription }
    }

    func finish(_ urls: [URL]) {
        let done = Set(urls)
        pending.removeAll { done.contains($0) }
        selected.subtract(done)
        for url in done {
            pageCounts[url] = nil
            tickets[url] = nil
            choices[url] = nil
            items[url] = nil
            issues[url] = nil
            loading.remove(url)
        }
        if pending.isEmpty {
            cancelClock()
            panel?.orderOut(nil)
            panel?.contentView = nil
            panel = nil
        }
    }

    func clear() { pause(); finish(pending) }
    func stop() {
        timer?.invalidate()
        timer = nil
        known.removeAll()
        previous.removeAll()
        folder = nil
        failure = nil
        clear()
    }

    func present() {
        guard !pending.isEmpty, send != nil else { return }
        if panel == nil {
            let p = ArrivalPanel(contentRect: NSRect(x: 0, y: 0, width: 414, height: 365),
                                 styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
            p.watcher = self
            p.level = .floating
            p.hidesOnDeactivate = false
            p.isReleasedWhenClosed = false
            p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
            p.contentView = NSHostingView(rootView: ArrivalView(watcher: self))
            if let frame = NSScreen.main?.visibleFrame {
                p.setFrameTopLeftPoint(NSPoint(x: frame.maxX - 430, y: frame.maxY - 14))
            }
            panel = p
        }
        panel?.orderFrontRegardless()
    }
}

final class ArrivalPanel: NSPanel {
    weak var watcher: FolderWatch?
    override var canBecomeKey: Bool { true }
    override func sendEvent(_ event: NSEvent) {
        switch event.type {
        case .leftMouseDown, .rightMouseDown, .keyDown, .scrollWheel: watcher?.pause()
        default: break
        }
        super.sendEvent(event)
    }
}

struct ArrivalView: View {
    @ObservedObject var watcher: FolderWatch
    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Label("发现新文件", systemImage: "folder.badge.plus").font(.headline)
                Spacer()
                Text(watcher.summary).font(.callout).monospacedDigit()
            }
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: 9) {
                    ForEach(watcher.pending, id: \.self) { url in
                        ArrivalRow(watcher: watcher, url: url)
                    }
                }
            }
            if let failure = watcher.failure { Text(failure).foregroundStyle(.red).lineLimit(2) }
            if watcher.requiresOffice {
                Button(Office.available ? "重新读取表格" : "安装 LibreOffice 并读取表格…") {
                    watcher.pause()
                    Task { @MainActor in
                        if await OfficeSetup.shared.ensure() { watcher.retryOffice() }
                    }
                }
            }
            Picker("打印机", selection: Binding(get: { watcher.printer }, set: { watcher.pause(); watcher.printer = $0 })) {
                Text("系统打印面板").tag("")
                ForEach(NSPrinter.printerNames, id: \.self) { Text($0).tag($0) }
            }
            if let seconds = watcher.seconds {
                Text("\(seconds) 秒后自动打印 · 移入或操作即停止倒计时").foregroundStyle(Color.accentColor)
            } else {
                Text("请核对文件和工作表，手动确认打印。").foregroundStyle(.secondary)
            }
            HStack {
                Button("取消") { watcher.clear() }.testPoint("cancel")
                Spacer()
                Button("在主窗口打开") { watcher.transfer() }.disabled(!watcher.eligible).testPoint("transfer")
                Button("打印所选…") { watcher.submit() }.disabled(!watcher.eligible)
                    .buttonStyle(.borderedProminent).testPoint("print")
            }
        }.padding(16).frame(width: 414, height: 365)
        .background(Color(nsColor: .windowBackgroundColor))
        .disabled(watcher.submitting)
        .onHover { if $0 { watcher.pause() } }
    }
}

struct ArrivalRow: View {
    @ObservedObject var watcher: FolderWatch
    let url: URL
    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            HStack {
                Toggle(url.lastPathComponent, isOn: Binding(get: { watcher.selected.contains(url) }, set: { checked in
                    watcher.pause()
                    if checked { watcher.selected.insert(url) } else { watcher.selected.remove(url) }
                })).lineLimit(1).truncationMode(.middle).help(url.path).testPoint(url.lastPathComponent)
                Spacer()
                if watcher.loading.contains(url) { ProgressView().controlSize(.small) }
                else if watcher.choices[url]?.isEmpty == true { Text("需选表").foregroundStyle(.orange) }
                else if let count = watcher.pageCounts[url] { Text("\(count) 页").monospacedDigit() }
            }
            if let problem = watcher.issues[url] { Text(problem).font(.caption).foregroundStyle(.red) }
            if let book = watcher.items[url]?.workbook, book.names.count > 1 {
                ScrollView(.horizontal) {
                    HStack {
                        ForEach(book.names, id: \.self) { name in
                            Toggle(name, isOn: Binding(get: { watcher.choices[url]?.contains(name) == true },
                                set: { watcher.toggleSheet(name, file: url, checked: $0) }))
                                .testPoint(url.lastPathComponent + "-" + name)
                        }
                    }.padding(.bottom, 3)
                }.padding(.leading, 21).disabled(!watcher.selected.contains(url) || watcher.loading.contains(url))
            }
        }
    }
}

struct TrayMenu: View {
    @ObservedObject var watcher: FolderWatch
    let history: History
    @Environment(\.openWindow) private var openWindow
    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Label("NightPrint", systemImage: "printer.fill").font(.headline)
                Spacer()
                Button("打开主窗口") {
                    NSApp.activate(ignoringOtherApps: true)
                    openWindow(id: "queue")
                    MainWindowHook.shared.window?.makeKeyAndOrderFront(nil)
                }
            }
            if let folder = watcher.folder {
                HStack {
                    Label(folder.lastPathComponent, systemImage: "eye").lineLimit(1).help(folder.path)
                    Spacer()
                    Button("停止监视") { watcher.stop() }.buttonStyle(.link)
                }
            }
            if !watcher.pending.isEmpty {
                Divider()
                Button("查看新增文件 · \(watcher.summary)") { watcher.pause(); watcher.present() }
            }
            Divider()
            Button("退出 NightPrint") { NSApp.terminate(nil) }.buttonStyle(.link)
        }.padding(14).frame(width: 365).onAppear { if !watcher.pending.isEmpty { watcher.pause() } }
    }
}

struct WatchSelection: View {
    @ObservedObject var watcher: FolderWatch
    var body: some View {
        HStack {
            Label("新增文件 · \(watcher.summary)", systemImage: "folder.badge.plus").font(.headline)
            Spacer()
            Button("核对文件") { watcher.pause(); watcher.present() }
            Button("取消") { watcher.clear() }
        }.padding(.horizontal).padding(.vertical, 8).background(Color.accentColor.opacity(0.09))
    }
}
