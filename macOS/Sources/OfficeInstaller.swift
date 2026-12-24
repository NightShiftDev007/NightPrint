import AppKit
import CryptoKit
import SwiftUI

/// The DMG is downloaded only after confirmation. Pin each build to the digest
/// published in the Document Foundation mirror list for that CPU architecture.
enum OfficeInstaller {
    static let version = "26.8.4"
    #if arch(arm64)
    static let cpu = "Apple Silicon"
    static let relative = "aarch64/LibreOffice_26.8.4_MacOS_aarch64.dmg"
    static let expectedBytes: Int64 = 300784028
    static let digest = "f12ba7fd6704a3c18b0db57aeccdb6b2e7f5dd324226450866ac2c5ceaf0c5ae"
    #else
    static let cpu = "Intel"
    static let relative = "x86_64/LibreOffice_26.8.4_MacOS_x86-64.dmg"
    static let expectedBytes: Int64 = 311893504
    static let digest = "c0600e14f6bc3187b4edeacb770ddbfd6d63ed9f5b8ce27581e9b02e139ce946"
    #endif
    static let source = URL(string: "https://download.documentfoundation.org/libreoffice/stable/\(version)/mac/\(relative)")!
    static let manual = URL(string: "https://www.libreoffice.org/download/")!
    static var destination: URL {
        #if NIGHTPRINT_QA
        if let directory = Office.isolatedApplications { return directory.appendingPathComponent("LibreOffice.app") }
        #endif
        return FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Applications/LibreOffice.app")
    }

    enum Step: Equatable {
        case download(Mirror, Int, Int64, Int64, Int), verify, install, validate
        var label: String {
            switch self {
            case let .download(mirror, attempt, bytes, rate, idle):
                let source = "\(mirror.rawValue) · \(attempt)/4"
                if bytes == 0 { return "连接中 · \(source) · \(max(0, 15-idle)) 秒无响应后换源" }
                let speed = rate < 1_000_000 ? String(format: "%.1f KB/s", Double(rate)/1000) : String(format: "%.1f MB/s", Double(rate)/1_000_000)
                let received = bytes < 1_000_000 ? String(format: "%.1f KB", Double(bytes)/1000) : String(format: "%.1f MB", Double(bytes)/1_000_000)
                let progress = String(format: "%.1f%%", Double(bytes)*100/Double(expectedBytes))
                let status = idle >= 2 ? "\(max(0, 15-idle)) 秒后换源" : speed
                return "\(source) · \(received) · \(progress) · \(status)"
            case .verify: return "正在核对安装包…"
            case .install: return "正在安装到当前用户的应用程序目录…"
            case .validate: return "正在验证应用签名…"
            }
        }
    }

    static func verify(_ url: URL) throws {
        let invalid = PrintIssue("安装包校验未通过，未安装任何文件。请重试或从官网下载。")
        let file = try FileHandle(forReadingFrom: url)
        defer { try? file.close() }
        guard try file.seekToEnd() == UInt64(expectedBytes) else { throw invalid }
        try file.seek(toOffset: 0)
        var hash = SHA256()
        while let data = try file.read(upToCount: 1024 * 1024), !data.isEmpty {
            try Task.checkCancellation()
            hash.update(data: data)
        }
        guard hash.finalize().map({ String(format: "%02x", $0) }).joined() == digest else { throw invalid }
    }

    static func install(preferred: Mirror?, update: @escaping @Sendable (Step) -> Void) async throws {
        let fm = FileManager.default
        let target = destination
        let parent = target.deletingLastPathComponent()
        if Office.available { return }
        guard !fm.fileExists(atPath: target.path) else {
            throw PrintIssue("目标位置已有 LibreOffice，无法使用且不会覆盖。请手动检查后重试。")
        }

        let file = try await fetch(preferred: preferred, update: update) { mirror, url, index in
            try await transfer(mirror, to: url, attempt: index, update: update)
        }
        defer { try? fm.removeItem(at: file) }
        try Task.checkCancellation()
        try fm.createDirectory(at: parent, withIntermediateDirectories: true)
        let temp = parent.appendingPathComponent(".NightPrint-\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: temp, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        let mount = temp.appendingPathComponent("volume", isDirectory: true)
        var mounted = false
        defer {
            if mounted {
                do {
                    try Office.process("/usr/bin/hdiutil", args: ["detach", mount.path], root: temp)
                    mounted = false
                } catch { NSLog("NightPrint: 无法推出 LibreOffice 安装镜像") }
            }
            if !mounted { try? fm.removeItem(at: temp) }
        }
        let disk = temp.appendingPathComponent("LibreOffice.dmg")
        try fm.moveItem(at: file, to: disk)
        update(.install)
        do {
            try Office.process("/usr/bin/hdiutil", args: ["attach", disk.path, "-readonly", "-nobrowse", "-mountpoint", mount.path], root: temp)
            mounted = true
        } catch { throw PrintIssue("无法挂载 LibreOffice 安装镜像，请检查磁盘空间后重试。") }
        let sourceApp = mount.appendingPathComponent("LibreOffice.app")
        let staged = temp.appendingPathComponent("LibreOffice.app")
        try Task.checkCancellation()
        try fm.copyItem(at: sourceApp, to: staged)
        try Task.checkCancellation()
        update(.validate)
        guard fm.isExecutableFile(atPath: Office.binary(in: staged).path) else {
            throw PrintIssue("安装包中未找到 LibreOffice 转换程序。")
        }
        do {
            try Office.process("/usr/bin/codesign", args: ["--verify", "--deep", "--strict", staged.path], root: temp)
        } catch { throw PrintIssue("LibreOffice 签名验证失败，已停止安装。") }
        try Task.checkCancellation()
        if !Office.available { try fm.moveItem(at: staged, to: target) }
        guard Office.available else { throw PrintIssue("未找到可用的 LibreOffice，请核对安装位置。") }
    }
}

@MainActor
final class OfficeSetup: NSObject, ObservableObject, NSWindowDelegate {
    static let shared = OfficeSetup()
    @Published private(set) var step: OfficeInstaller.Step?
    @Published private(set) var failure: String?
    @Published private(set) var stopping = false
    @Published var preferred: OfficeInstaller.Mirror?
    private var restart = false
    private var generation = UUID()
    private var job: Task<Void, Never>?
    private var requests = [CheckedContinuation<Bool, Never>]()
    private(set) var panel: NSPanel?

    func ensure() async -> Bool {
        if Office.available { return true }
        return await withCheckedContinuation { continuation in
            requests.append(continuation)
            if let panel { panel.makeKeyAndOrderFront(nil); return }
            let window = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 500, height: 326),
                                 styleMask: [.titled, .closable], backing: .buffered, defer: false)
            window.title = "NightPrint · Office 文档支持"
            window.delegate = self
            window.hidesOnDeactivate = false
            window.isReleasedWhenClosed = false
            window.level = .floating
            window.contentView = NSHostingView(rootView: OfficePrompt(setup: self))
            window.center()
            panel = window
            window.makeKeyAndOrderFront(nil)
        }
    }

    func start() {
        guard job == nil else { return }
        if Office.available { finish(true); return }
        failure = nil
        let id = UUID()
        generation = id
        let choice = preferred
        step = .download(OfficeInstaller.Mirror.order(choice)[0], 1, 0, 0, 0)
        job = Task {
            do {
                try await OfficeInstaller.install(preferred: choice) { [weak self] stage in
                    Task { @MainActor in if self?.generation == id && self?.job != nil { self?.step = stage } }
                }
                finish(true)
            } catch {
                if Task.isCancelled {
                    if restart {
                        job = nil
                        restart = false
                        stopping = false
                        start()
                    } else { finish(false) }
                    return
                }
                step = nil
                job = nil
                failure = error.localizedDescription
            }
        }
    }

    func switchSource() {
        guard case .download(let current, _, _, _, _)? = step, !stopping else { return }
        let mirrors = OfficeInstaller.Mirror.order(nil)
        if let index = mirrors.firstIndex(of: current) { preferred = mirrors[(index + 1) % mirrors.count] }
        restart = true
        stopping = true
        job?.cancel()
    }

    func cancel() {
        restart = false
        if let job { stopping = true; job.cancel() }
        else { finish(Office.available) }
    }

    func windowShouldClose(_ sender: NSWindow) -> Bool { cancel(); return false }

    private func finish(_ ready: Bool) {
        panel?.orderOut(nil)
        panel?.contentView = nil
        panel = nil
        job = nil
        failure = nil
        step = nil
        stopping = false
        let waiting = requests
        requests.removeAll()
        for continuation in waiting { continuation.resume(returning: ready) }
        if ready { NotificationCenter.default.post(name: .officeReady, object: nil) }
    }
}

extension Notification.Name {
    static let officeReady = Notification.Name("NightPrint.officeReady")
}

struct OfficePrompt: View {
    @ObservedObject var setup: OfficeSetup
    var body: some View {
        VStack(alignment: .leading, spacing: 15) {
            Label("安装 LibreOffice", systemImage: "doc.badge.arrow.up").font(.title2.bold())
            Text("Word、Excel 和 PowerPoint 需要 LibreOffice 在本机排版。安装后会继续处理待导入的文档，原文件不会上传。")
                .fixedSize(horizontal: false, vertical: true)
            Text("官方版本 \(OfficeInstaller.version) · \(OfficeInstaller.cpu) · 约 \(OfficeInstaller.expectedBytes / 1_000_000) MB")
                .foregroundStyle(.secondary)
            Text("~/Applications/LibreOffice.app").font(.system(.caption, design: .monospaced))
            if let stage = setup.step {
                if case let .download(_, _, bytes, _, _) = stage, bytes > 0 {
                    ProgressView(value: Double(bytes), total: Double(OfficeInstaller.expectedBytes))
                } else { ProgressView().controlSize(.small) }
                Text(setup.stopping ? "正在停止并清理临时文件…" : stage.label).monospacedDigit().font(.callout)
            } else {
                Picker("首选下载源", selection: $setup.preferred) {
                    Text("自动选择").tag(OfficeInstaller.Mirror?.none)
                    ForEach(OfficeInstaller.Mirror.allCases, id: \.self) { mirror in
                        Text(mirror.rawValue).tag(Optional(mirror))
                    }
                }
                if let failure = setup.failure {
                    Text(failure).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true)
                }
            }
            HStack {
                if setup.step == nil {
                    Link("前往官网", destination: OfficeInstaller.manual)
                }
                if case .download? = setup.step {
                    Button("换源重下") { setup.switchSource() }.disabled(setup.stopping).testPoint("office-switch")
                }
                Spacer()
                Button(setup.step == nil ? "暂不安装" : "取消安装") { setup.cancel() }
                    .disabled(setup.stopping).keyboardShortcut(.cancelAction).testPoint("office-cancel")
                if setup.step == nil {
                    Button(setup.failure == nil ? "下载并安装" : "重试") { setup.start() }
                        .buttonStyle(.borderedProminent).testPoint("office-install")
                }
            }
        }.padding(22).frame(width: 500)
    }
}
