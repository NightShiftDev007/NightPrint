import SwiftUI
import AppKit

final class FolderWatch: ObservableObject {
    struct Stamp: Equatable {
        let size: Int
        let modified: Date
    }
    @Published private(set) var folder: URL?
    @Published private(set) var pending: [URL] = []
    @Published var selected = Set<URL>()
    @Published private(set) var pageCounts = [URL: Int]()
    @Published var delivery = [URL]()
    @Published var failure: String?
    private var known = Set<URL>()
    private var previous = [URL: Stamp]()
    private var timer: Timer?

    func choose() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.prompt = "开始监视"
        panel.message = "仅监视本层新增的 PDF、图片与文本。已有文件会跳过，打印前会请你确认。"
        guard panel.runModal() == .OK, let url = panel.url else { return }
        start(url)
    }

    func start(_ url: URL) {
        stop()
        do {
            known = Set(try snapshot(url).keys)
            folder = url
            timer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in self?.scan() }
        } catch { failure = error.localizedDescription }
    }

    private func snapshot(_ url: URL) throws -> [URL: Stamp] {
        let keys: Set<URLResourceKey> = [.fileSizeKey, .contentModificationDateKey, .isRegularFileKey, .isSymbolicLinkKey]
        let files = try FileManager.default.contentsOfDirectory(at: url, includingPropertiesForKeys: Array(keys), options: .skipsHiddenFiles)
        var result = [URL: Stamp]()
        for file in files where printSource(file) {
            guard let info = try? file.resourceValues(forKeys: keys), let size = info.fileSize,
                  let modified = info.contentModificationDate else { continue }
            result[file] = Stamp(size: size, modified: modified)
        }
        return result
    }

    func scan() {
        guard let folder else { return }
        do {
            let now = try snapshot(folder)
            known.formIntersection(now.keys)
            // 提示期间又被写入的文件要重新等待稳定，不能沿用先前的页数。
            let changed = pending.filter { now[$0] != previous[$0] }
            if !changed.isEmpty {
                let stale = Set(changed)
                known.subtract(stale)
                pending.removeAll { stale.contains($0) }
                for url in changed { pageCounts[url] = nil }
            }
            selected.formIntersection(pending)
            let ready = now.keys.filter { !known.contains($0) && now[$0] == previous[$0] && (now[$0]?.size ?? 0) > 0 }
                .sorted { $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedAscending }
            previous = now
            if !ready.isEmpty {
                known.formUnion(ready)
                pending.append(contentsOf: ready)
                selected.formUnion(ready)
                for url in ready {
                    pageCounts[url] = autoreleasepool { try? QueueFile(url).source.pageCount }
                }
                NSApp.requestUserAttention(.informationalRequest)
            }
        } catch {
            stop()
            failure = "监视已停止 · \(error.localizedDescription)"
        }
    }

    var chosen: [URL] { pending.filter { selected.contains($0) } }

    var summary: String {
        let counts = chosen.compactMap { pageCounts[$0] }
        let total = counts.count == selected.count ? "\(counts.reduce(0, +)) 页" : "页数待核对"
        return "已选 \(selected.count)/\(pending.count) · \(total)"
    }

    func prepare(_ urls: [URL]) throws -> PrintBatch {
        guard let folder, !urls.isEmpty else { throw PrintIssue("请先选择新增文件。") }
        let current = try snapshot(folder)
        let items = try urls.map { url -> QueueFile in
            guard pending.contains(url), current[url] != nil, current[url] == previous[url] else {
                throw PrintIssue("\(url.lastPathComponent) 已变动，请重新核对后再打印。")
            }
            do { return try QueueFile(url) }
            catch { throw PrintIssue("\(url.lastPathComponent) · \(error.localizedDescription)") }
        }
        return try PrintBatch(items)
    }

    func finish(_ urls: [URL]) {
        let done = Set(urls)
        pending.removeAll { done.contains($0) }
        selected.subtract(done)
        for url in done { pageCounts[url] = nil }
    }

    func clear() { finish(pending) }
    func stop() {
        timer?.invalidate()
        timer = nil
        known.removeAll()
        previous.removeAll()
        folder = nil
        failure = nil
        clear()
    }
}

struct TrayMenu: View {
    @ObservedObject var watcher: FolderWatch
    let history: History
    @AppStorage("savePrintHistory") private var saveHistory = true
    @Environment(\.openWindow) private var openWindow

    private func showQueue() {
        NSApp.unhide(nil)
        NSApp.activate(ignoringOtherApps: true)
        openWindow(id: "queue")
    }

    private func printNew() {
        let urls = watcher.chosen
        // 系统面板关闭前不移除提示，取消或导入失败时保留勾选状态。
        NSApp.activate(ignoringOtherApps: true)
        do {
            let document = try watcher.prepare(urls).compose()
            let job = try printOperation(for: document)
            guard job.run() else { return }
            if saveHistory {
                history.add("监视文件夹 · \(urls.first?.lastPathComponent ?? "")（\(urls.count) 个文件）", pages: document.pageCount)
            }
            watcher.finish(urls)
        } catch {
            NSAlert(error: error).runModal()
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Label("NightPrint", systemImage: "printer.fill").font(.headline)
                Spacer()
                Button("打开主窗口") { showQueue() }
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
                HStack {
                    Text(watcher.summary).fontWeight(.medium)
                    Spacer()
                    Button("全选") { watcher.selected = Set(watcher.pending) }.buttonStyle(.link)
                    Button("忽略全部") { watcher.clear() }.buttonStyle(.link)
                }
                ScrollView {
                    LazyVStack(spacing: 7) {
                        ForEach(watcher.pending, id: \.self) { url in
                            HStack {
                                Toggle(url.lastPathComponent, isOn: Binding(get: { watcher.selected.contains(url) }, set: { checked in
                                    if checked { watcher.selected.insert(url) } else { watcher.selected.remove(url) }
                                })).lineLimit(1).truncationMode(.middle).help(url.path)
                                Spacer()
                                Text(watcher.pageCounts[url].map { "\($0) 页" } ?? "待核对").foregroundStyle(.secondary)
                            }
                        }
                    }.padding(.vertical, 4)
                }.frame(height: min(240, CGFloat(watcher.pending.count) * 29 + 8))
                Text("只打印勾选的新文件，每份 1 份。需要调整选页或排版时，请加入主窗口。")
                    .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                HStack {
                    Button("加入主窗口") {
                        let chosen = watcher.chosen
                        watcher.delivery.append(contentsOf: chosen)
                        watcher.finish(chosen)
                        showQueue()
                    }
                    Spacer()
                    Button("打印所选…") { printNew() }.buttonStyle(.borderedProminent)
                }.disabled(watcher.selected.isEmpty)
            }
            Divider()
            Button("退出 NightPrint") { NSApp.terminate(nil) }.buttonStyle(.link)
        }.padding(14).frame(width: 365)
    }
}

struct WatchSelection: View {
    @ObservedObject var watcher: FolderWatch
    let add: ([URL]) -> Void

    var body: some View {
        HStack(spacing: 14) {
            Label(watcher.summary, systemImage: "folder.badge.plus").font(.headline)
            ScrollView(.horizontal) {
                HStack {
                    ForEach(watcher.pending, id: \.self) { url in
                        Toggle(url.lastPathComponent + (watcher.pageCounts[url].map { " · \($0) 页" } ?? ""), isOn: Binding(get: { watcher.selected.contains(url) }, set: { checked in
                            if checked { watcher.selected.insert(url) } else { watcher.selected.remove(url) }
                        })).toggleStyle(.checkbox).help(url.path)
                    }
                }.padding(.vertical, 4)
            }
            Button("忽略全部") { watcher.clear() }
            Button("加入队列") {
                let files = watcher.chosen
                watcher.finish(files)
                add(files)
            }.disabled(watcher.selected.isEmpty).buttonStyle(.borderedProminent)
        }.padding(.horizontal).padding(.vertical, 8).background(Color.accentColor.opacity(0.09))
    }
}
