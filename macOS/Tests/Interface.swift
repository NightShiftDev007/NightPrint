import SwiftUI
import AppKit
import PDFKit

// Only compiled into the standalone QA host. Every event is addressed to our own window.
struct TestPoint: NSViewRepresentable {
    let name: String
    final class Marker: NSView {
        var key = ""
        override func hitTest(_ point: NSPoint) -> NSView? { nil }
    }
    func makeNSView(context: Context) -> Marker { Marker() }
    func updateNSView(_ view: Marker, context: Context) { view.key = name }
}

extension Check {
    @MainActor static func pump(_ seconds: TimeInterval) {
        let end = Date().addingTimeInterval(seconds)
        repeat {
            RunLoop.current.run(until: Date().addingTimeInterval(0.015))
            while let event = NSApp.nextEvent(matching: .any, until: .distantPast, inMode: .default, dequeue: true) {
                NSApp.sendEvent(event)
            }
        } while Date() < end
    }

    @MainActor static func marker(_ key: String, in view: NSView) -> NSView? {
        if let point = view as? TestPoint.Marker, point.key == key, !point.isHiddenOrHasHiddenAncestor { return point }
        for child in view.subviews {
            if let point = marker(key, in: child) { return point }
        }
        return nil
    }

    @MainActor static func click(_ key: String, window: NSWindow) throws {
        pump(0.15)
        guard let root = window.contentView, let point = marker(key, in: root) else { throw PrintIssue("missing control \(key)") }
        let bounds = point.convert(point.bounds, to: nil)
        let location = NSPoint(x: bounds.midX, y: bounds.midY)
        for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
            let event = NSEvent.mouseEvent(with: type, location: location, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                            windowNumber: window.windowNumber, context: nil, eventNumber: 1, clickCount: 1, pressure: 1)!
            NSApp.postEvent(event, atStart: false)
        }
        pump(0.22)
    }

    @MainActor static func exerciseUI(_ dir: URL, image: CGImage) throws {
        NSApp.setActivationPolicy(.regular)
        NSApp.finishLaunching()
        NSApp.activate(ignoringOtherApps: true)
        let root = dir.appendingPathComponent("local")
        let defaults = UserDefaults.standard
        let keys = ["storageRoot", "setupDone", "closeAction", "savePrintHistory"]
        let old = keys.map { defaults.object(forKey: $0) }
        defer {
            for (key, value) in zip(keys, old) { defaults.set(value, forKey: key) }
        }
        defaults.set(root, forKey: "storageRoot")
        let history = History()
        let win = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 900, height: 610),
                           styleMask: [.titled, .closable], backing: .buffered, defer: false)
        win.isReleasedWhenClosed = false
        win.contentView = NSHostingView(rootView: PreferencesView(history: history, first: true))
        win.center()
        win.makeKeyAndOrderFront(nil)
        defer { win.close() }
        pump(0.5)
        try click("setup-0", window: win)
        try click("setup-1", window: win)
        try check(marker("setup-2", in: win.contentView!) != nil, "UI setup through summary")
        history.add("example", pages: 2)
        try LocalData.store(Data("[]".utf8), key: LocalData.templates)
        let other = dir.appendingPathComponent("other")
        try LocalData.switchRoot(to: other)
        history.reload()
        try check(history.records.first?.name == "example" && FileManager.default.fileExists(atPath: root.appendingPathComponent(LocalData.history).path), "history copied, source retained")
        try check(try LocalData.load(LocalData.templates) == Data("[]".utf8), "template migration")
        let card = CardFace(image: image)
        let marked = try CardPrint.compose([card, card], watermark: "仅供测试")
        let page = marked.page(at: 0)!
        try check(abs(page.bounds(for: .mediaBox).width - 210 * CardPrint.mm) < 0.1 && !CardPrint.rect(0).intersects(CardPrint.rect(1)), "card A4 non-overlap")
        let unmarked = try CardPrint.flatten(image, watermark: "")
        let rendered = try CardPrint.flatten(image, watermark: "TEST")
        try check((unmarked.dataProvider?.data as Data?) != (rendered.dataProvider?.data as Data?), "watermark changes pixels")
        var crossed = card
        crossed.corners.swapAt(0, 2)
        try reject("invalid crop") { _ = try crossed.corrected() }
        win.contentView = NSHostingView(rootView: CardStudio(history: history, sources: [], front: card))
        pump(0.6)
        try check(marker("card-preview-0", in: win.contentView!) != nil, "UI generated ID preview")
        try click("rotate", window: win)
        pump(0.5)
        try check(marker("card-preview-1", in: win.contentView!) != nil, "UI rotates and redraws card preview")
        try click("private-on", window: win)
        try check(marker("private-off", in: win.contentView!) != nil, "UI card privacy toggle")
        if FileManager.default.isExecutableFile(atPath: Office.executable.path) {
            let file = try QueueFile(workbook(dir, name: "UI"))
            var applied: QueueFile?
            win.contentView = NSHostingView(rootView: SheetPicker(file: file) { applied = $0 })
            try click("首页", window: win)
            try click("sheets-ok", window: win)
            let end = Date().addingTimeInterval(60)
            while applied == nil && Date() < end { pump(0.1) }
            try check(applied?.workbook?.chosen == ["明细 & 备注"] && applied?.source.pageCount == 1, "UI worksheet selection and repagination")
        }
        win.orderOut(nil)
        let incoming = dir.appendingPathComponent("UI-watch")
        try FileManager.default.createDirectory(at: incoming, withIntermediateDirectories: false)
        let watcher = FolderWatch()
        defer { watcher.stop() }
        var sends = [Int]()
        watcher.send = { pdf, _, _ in sends.append(pdf.pageCount); return true }
        watcher.start(incoming, printer: "QA", auto: true)
        func arrive(_ file: String) throws {
            try file.write(to: incoming.appendingPathComponent(file), atomically: true, encoding: .utf8)
        }
        try arrive("alpha.txt")
        try arrive("beta.txt")
        watcher.scan()
        watcher.scan()
        pump(0.25)
        guard let panel = NSApp.windows.first(where: { $0 is ArrivalPanel && $0.isVisible }) else { throw PrintIssue("arrival panel missing") }
        panel.makeKeyAndOrderFront(nil)
        try click("alpha.txt", window: panel)
        pump(3.2)
        try check(sends.isEmpty && watcher.chosen.count == 1 && watcher.seconds == nil, "UI selection stops countdown")
        try click("transfer", window: panel)
        try check(watcher.delivery.map(\.name) == ["beta.txt"] && watcher.pending.count == 1, "UI transfers checked subset")
        try click("cancel", window: panel)
        try check(!watcher.popupVisible && watcher.pending.isEmpty && sends.isEmpty, "UI cancel closes panel")
        try arrive("auto.txt")
        watcher.scan()
        watcher.scan()
        pump(3.6)
        try check(sends == [1] && watcher.pending.isEmpty, "UI auto-submit once to mock printer")
        if FileManager.default.isExecutableFile(atPath: Office.executable.path) {
            for name in ["A.xlsx", "B.xlsx"] {
                try FileManager.default.copyItem(at: dir.appendingPathComponent("UI.xlsx"), to: incoming.appendingPathComponent(name))
            }
            watcher.scan()
            watcher.scan()
            func waitForConversion() throws {
                let end = Date().addingTimeInterval(75)
                while !watcher.loading.isEmpty && Date() < end { pump(0.1) }
                try check(watcher.loading.isEmpty && watcher.issues.isEmpty, "watcher finished worksheet conversion")
            }
            try waitForConversion()
            pump(3.4)
            try check(!watcher.eligible && watcher.seconds == nil && sends == [1], "multi-sheet batch blocks auto-print")
            guard let sheets = NSApp.windows.first(where: { $0 is ArrivalPanel && $0.isVisible }) else { throw PrintIssue("worksheet panel missing") }
            sheets.makeKeyAndOrderFront(nil)
            try click("A.xlsx-首页", window: sheets)
            try waitForConversion()
            try check(!watcher.eligible, "second workbook still needs selection")
            try click("B.xlsx-明细 & 备注", window: sheets)
            try waitForConversion()
            let batch = try watcher.prepare(watcher.chosen).compose()
            try check(batch.pageCount == 2 && batch.page(at: 0)?.string?.contains("FIRST") == true &&
                      batch.page(at: 1)?.string?.contains("SECOND") == true, "two different selections on the same popup")
            try click("print", window: sheets)
            try check(sends == [1, 2] && watcher.pending.isEmpty, "UI confirms one merged batch to mock device")
        }
    }
}
