import SwiftUI
import ServiceManagement

extension View {
    func testPoint(_ name: String) -> some View {
        #if NIGHTPRINT_QA
        return background(TestPoint(name: name).allowsHitTesting(false))
        #else
        return self
        #endif
    }
}

enum LocalData {
    static let standard = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appendingPathComponent("NightPrint", isDirectory: true)
    static var root: URL { UserDefaults.standard.url(forKey: "storageRoot") ?? standard }
    static var outputs: URL { root.appendingPathComponent("printout", isDirectory: true) }
    static let history = "history/records.json"
    static let templates = "data/templates.json"

    static func prepare(_ url: URL) throws {
        let fm = FileManager.default
        for name in ["data", "history", "printout"] {
            let folder = url.appendingPathComponent(name, isDirectory: true)
            try fm.createDirectory(at: folder, withIntermediateDirectories: true)
            guard fm.isWritableFile(atPath: folder.path) else { throw PrintIssue("无法写入所选目录，请重新选择。") }
        }
    }

    static func switchRoot(to url: URL) throws {
        try prepare(url)
        for key in [history, templates, "data/rules.json"] {
            let old = root.appendingPathComponent(key)
            let new = url.appendingPathComponent(key)
            if FileManager.default.fileExists(atPath: old.path), !FileManager.default.fileExists(atPath: new.path) {
                try FileManager.default.copyItem(at: old, to: new)
            }
        }
        UserDefaults.standard.set(url, forKey: "storageRoot")
    }

    static func load(_ key: String) throws -> Data? {
        try prepare(root)
        let url = root.appendingPathComponent(key)
        if FileManager.default.fileExists(atPath: url.path) { return try Data(contentsOf: url) }
        guard key == history || key == templates else { return nil }
        let legacy = key == history ? "NightPrint.printHistory" : "printPresets"
        guard let data = UserDefaults.standard.data(forKey: legacy) else { return nil }
        try data.write(to: url, options: .atomic)
        UserDefaults.standard.removeObject(forKey: legacy)
        return data
    }

    static func store(_ data: Data, key: String) throws {
        try prepare(root)
        try data.write(to: root.appendingPathComponent(key), options: .atomic)
    }
}

enum CloseChoice: String, CaseIterable {
    case ask = "每次询问"
    case hide = "收起到菜单栏"
    case quit = "退出程序"
}

struct PreferencesView: View {
    let history: History
    let first: Bool
    @Environment(\.dismiss) private var dismiss
    @State private var step = 0
    @State private var close = CloseChoice(rawValue: UserDefaults.standard.string(forKey: "closeAction") ?? "") ?? .ask
    @State private var login = SMAppService.mainApp.status == .enabled || SMAppService.mainApp.status == .requiresApproval
    @State private var folder = LocalData.root
    @State private var keep = UserDefaults.standard.object(forKey: "savePrintHistory") as? Bool ?? true
    @State private var message: String?
    @State private var approval = false
    @State private var officeReady = Office.available
    private let pages = ["启动与关闭", "保存位置", "核对设置"]

    private func finish() {
        do {
            try LocalData.prepare(folder)
            let service = SMAppService.mainApp
            if login {
                if service.status != .enabled && service.status != .requiresApproval { try service.register() }
            } else if service.status == .enabled || service.status == .requiresApproval {
                try service.unregister()
            }
            try LocalData.switchRoot(to: folder)
            history.reload()
            let defaults = UserDefaults.standard
            defaults.set(keep, forKey: "savePrintHistory")
            defaults.set(close.rawValue, forKey: "closeAction")
            defaults.set(true, forKey: "setupDone")
            if login && service.status == .requiresApproval { approval = true }
            else { dismiss() }
        } catch {
            message = error.localizedDescription + (login ? "\n请确认已将应用放入「应用程序」，或先关闭登录启动。" : "")
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            Label(first ? "欢迎使用 NightPrint" : "NightPrint 设置", systemImage: "printer.fill").font(.title.bold())
            HStack {
                ForEach(pages.indices, id: \.self) { i in
                    Button { step = i } label: {
                        Text("\(i + 1)  \(pages[i])").frame(maxWidth: .infinity).padding(9)
                            .background(step == i ? Color.accentColor.opacity(0.15) : Color.clear, in: RoundedRectangle(cornerRadius: 8))
                    }.buttonStyle(.plain)
                }
            }
            GroupBox {
                VStack(alignment: .leading, spacing: 14) {
                    if step == 0 {
                        Toggle("登录 Mac 时自动启动", isOn: $login).toggleStyle(.switch)
                        Text("默认关闭。启用后 macOS 可能会要求你在「系统设置」中允许登录项。").foregroundStyle(.secondary)
                        Divider()
                        Picker("关闭主窗口时", selection: $close) {
                            ForEach(CloseChoice.allCases, id: \.self) { choice in Text(choice.rawValue).tag(choice) }
                        }
                        Text("收起后保留当前队列和文件夹监视。完全退出前请手动保存队列。").foregroundStyle(.secondary)
                        Divider()
                        HStack {
                            Label("Office 文档支持", systemImage: "doc.text")
                            Spacer()
                            if officeReady { Label("LibreOffice 已安装", systemImage: "checkmark.circle").foregroundStyle(.green) }
                            else {
                                Button("安装 LibreOffice…") {
                                    Task { @MainActor in officeReady = await OfficeSetup.shared.ensure() }
                                }
                            }
                        }
                    } else if step == 1 {
                        HStack {
                            Label("保存位置", systemImage: "folder").font(.headline)
                            Spacer()
                            Button("恢复默认") { folder = LocalData.standard }
                            Button("更改…") {
                                let panel = NSOpenPanel()
                                panel.canChooseDirectories = true
                                panel.canChooseFiles = false
                                panel.canCreateDirectories = true
                                if panel.runModal() == .OK, let url = panel.url { folder = url }
                            }
                        }
                        Text(folder.path).textSelection(.enabled).lineLimit(2).truncationMode(.middle)
                        Text("模板、历史和默认 PDF 输出共用这一位置。更改后只复制缺少的模板和历史，保留原目录和已导出的 PDF。").foregroundStyle(.secondary)
                        Divider()
                        Toggle("在本机保存最近 200 条打印历史", isOn: $keep)
                    } else {
                        LabeledContent("登录启动", value: login ? "开启" : "关闭")
                        LabeledContent("关闭窗口", value: close.rawValue)
                        LabeledContent("打印历史", value: keep ? "保留最近 200 条" : "不再记录")
                        LabeledContent("保存位置", value: folder.path)
                        Text("设置可以随时从主窗口右上角的齿轮重新打开。").foregroundStyle(.secondary)
                    }
                }.padding(14).frame(maxWidth: .infinity, minHeight: 185, alignment: .topLeading)
            }
            HStack {
                if first {
                    Button("使用默认设置") {
                        login = false
                        close = .ask
                        keep = true
                        folder = LocalData.standard
                        finish()
                    }
                } else {
                    Button("取消") { dismiss() }.keyboardShortcut(.cancelAction)
                }
                Spacer()
                if step > 0 { Button("上一步") { step -= 1 } }
                Button(step == 2 ? "完成设置" : "下一步") {
                    if step < 2 { step += 1 } else { finish() }
                }.buttonStyle(.borderedProminent).keyboardShortcut(.defaultAction).testPoint("setup-\(step)")
            }
        }.frame(width: 588).padding(24)
        .interactiveDismissDisabled(first)
        .modifier(ProblemAlert(message: $message))
        .alert("请在系统设置中允许 NightPrint 登录启动", isPresented: $approval) {
            Button("打开登录项") { SMAppService.openSystemSettingsLoginItems(); dismiss() }
            Button("稍后") { dismiss() }
        }
    }
}

// 保留 SwiftUI 自身的窗口委托和生命周期，只在主窗口处理用户的关闭请求。
final class MainWindowHook: NSObject, NSWindowDelegate {
    static let shared = MainWindowHook()
    weak var window: NSWindow?
    private weak var original: NSWindowDelegate?
    func attach(_ window: NSWindow) {
        if window.delegate === self { return }
        self.window = window
        original = window.delegate
        window.delegate = self
    }
    override func responds(to selector: Selector!) -> Bool {
        super.responds(to: selector) || (original?.responds(to: selector) ?? false)
    }
    override func forwardingTarget(for selector: Selector!) -> Any? {
        if original?.responds(to: selector) == true { return original }
        return super.forwardingTarget(for: selector)
    }
    func windowShouldClose(_ sender: NSWindow) -> Bool {
        var action = CloseChoice(rawValue: UserDefaults.standard.string(forKey: "closeAction") ?? "") ?? .ask
        if action == .ask {
            let alert = NSAlert()
            alert.messageText = "关闭 NightPrint？"
            alert.informativeText = "收起后队列和监视会继续保留。退出会丢弃未保存的队列。"
            alert.addButton(withTitle: "收起到菜单栏")
            alert.addButton(withTitle: "退出程序")
            alert.addButton(withTitle: "取消").keyEquivalent = "\u{1b}"
            switch alert.runModal() {
            case .alertFirstButtonReturn: action = .hide
            case .alertSecondButtonReturn: action = .quit
            default: return false
            }
        }
        if action == .hide { sender.orderOut(nil) }
        if action == .quit { NSApp.terminate(nil) }
        return false
    }
}

struct WindowLink: NSViewRepresentable {
    final class Link: NSView {
        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            if let window { DispatchQueue.main.async { MainWindowHook.shared.attach(window) } }
        }
    }
    func makeNSView(context: Context) -> NSView { Link() }
    func updateNSView(_ view: NSView, context: Context) {}
}
