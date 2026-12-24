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
        case download(Int), verify, install, validate
        var label: String {
            switch self {
            case .download(let percent): return "正在下载 LibreOffice · \(percent)%"
            case .verify: return "正在核对安装包…"
            case .install: return "正在安装到当前用户的应用程序目录…"
            case .validate: return "正在验证应用签名…"
            }
        }
    }

    private final class Download: NSObject, URLSessionDownloadDelegate, @unchecked Sendable {
        let update: @Sendable (Step) -> Void
        private var reported = 0
        init(_ update: @escaping @Sendable (Step) -> Void) { self.update = update }
        func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                        newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
            completionHandler(request.url?.scheme == "https" ? request : nil)
        }
        func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didFinishDownloadingTo location: URL) {}
        func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didWriteData bytesWritten: Int64,
                        totalBytesWritten: Int64, totalBytesExpectedToWrite: Int64) {
            if totalBytesWritten > expectedBytes { downloadTask.cancel(); return }
            let percent = Int(totalBytesWritten * 100 / expectedBytes)
            if percent > reported { reported = percent; update(.download(percent)) }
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

    static func install(update: @escaping @Sendable (Step) -> Void) async throws {
        let fm = FileManager.default
        let target = destination
        let parent = target.deletingLastPathComponent()
        if Office.available { return }
        guard !fm.fileExists(atPath: target.path) else {
            throw PrintIssue("目标位置已有 LibreOffice，无法使用且不会覆盖。请手动检查后重试。")
        }

        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 60
        config.timeoutIntervalForResource = 1800
        let session = URLSession(configuration: config)
        defer { session.invalidateAndCancel() }
        update(.download(0))
        let (file, response) = try await session.download(from: source, delegate: Download(update))
        defer { try? fm.removeItem(at: file) }
        guard let http = response as? HTTPURLResponse, http.statusCode == 200, http.url?.scheme == "https" else {
            throw PrintIssue("官方下载地址暂时不可用，请重试或从官网下载。")
        }
        update(.verify)
        try verify(file)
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
    private var job: Task<Void, Never>?
    private var requests = [CheckedContinuation<Bool, Never>]()
    private(set) var panel: NSPanel?

    func ensure() async -> Bool {
        if Office.available { return true }
        return await withCheckedContinuation { continuation in
            requests.append(continuation)
            if let panel { panel.makeKeyAndOrderFront(nil); return }
            let window = NSPanel(contentRect: NSRect(x: 0, y: 0, width: 500, height: 280),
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
        step = .download(0)
        job = Task {
            do {
                try await OfficeInstaller.install { [weak self] stage in
                    Task { @MainActor in if self?.job != nil { self?.step = stage } }
                }
                finish(true)
            } catch {
                if Task.isCancelled { finish(false); return }
                step = nil
                job = nil
                failure = error.localizedDescription
            }
        }
    }

    func cancel() {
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
                if case .download(let percent) = stage { ProgressView(value: Double(percent), total: 100) }
                else { ProgressView().controlSize(.small) }
                Text(setup.stopping ? "正在取消并清理临时文件…" : stage.label)
            } else if let failure = setup.failure {
                Text(failure).foregroundStyle(.red).fixedSize(horizontal: false, vertical: true)
            }
            HStack {
                if setup.step == nil {
                    Link("前往官网", destination: OfficeInstaller.manual)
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
