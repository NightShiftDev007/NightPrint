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
    @Published var failure: String?
    private var known = Set<URL>()
    private var previous = [URL: Stamp]()
    private var timer: Timer?

    func choose() {
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.prompt = "开始监视"
        panel.message = "仅监视本层新增的 PDF、图片与文本。已有文件会跳过，新文件需手动确认加入队列。"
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
            pending.removeAll { now[$0] == nil }
            selected.formIntersection(pending)
            let ready = now.keys.filter { !known.contains($0) && now[$0] == previous[$0] && (now[$0]?.size ?? 0) > 0 }
                .sorted { $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedAscending }
            previous = now
            if !ready.isEmpty {
                known.formUnion(ready)
                pending.append(contentsOf: ready)
                selected.formUnion(ready)
                NSApp.requestUserAttention(.informationalRequest)
            }
        } catch {
            stop()
            failure = "监视已停止 · \(error.localizedDescription)"
        }
    }

    func clear() { pending = []; selected.removeAll() }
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
    @Environment(\.openWindow) private var openWindow
    var body: some View {
        Button(watcher.pending.isEmpty ? "打开 NightPrint" : "查看 \(watcher.pending.count) 个新文件") {
            NSApp.unhide(nil)
            NSApp.activate(ignoringOtherApps: true)
            openWindow(id: "queue")
        }
        if let folder = watcher.folder {
            Text("正在监视 \(folder.lastPathComponent)")
            Button("停止监视") { watcher.stop() }
        }
        Divider()
        Button("退出 NightPrint") { NSApp.terminate(nil) }
    }
}

struct WatchSelection: View {
    @ObservedObject var watcher: FolderWatch
    let add: ([URL]) -> Void

    var body: some View {
        HStack(spacing: 14) {
            Label("新增 \(watcher.pending.count) 个文件", systemImage: "folder.badge.plus").font(.headline)
            ScrollView(.horizontal) {
                HStack {
                    ForEach(watcher.pending, id: \.self) { url in
                        Toggle(url.lastPathComponent, isOn: Binding(get: { watcher.selected.contains(url) }, set: { checked in
                            if checked { watcher.selected.insert(url) } else { watcher.selected.remove(url) }
                        })).toggleStyle(.checkbox).help(url.path)
                    }
                }.padding(.vertical, 4)
            }
            Button("忽略") { watcher.clear() }
            Button("加入队列") {
                let files = watcher.pending.filter { watcher.selected.contains($0) }
                watcher.clear()
                add(files)
            }.disabled(watcher.selected.isEmpty).buttonStyle(.borderedProminent)
        }.padding(.horizontal).padding(.vertical, 8).background(Color.accentColor.opacity(0.09))
    }
}
