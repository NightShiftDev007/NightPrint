import AppKit
import SwiftUI
import PDFKit

extension Check {
    @MainActor static func checkStudio(_ batch:PrintBatch) throws {
        var options = StudioOptions()
        func result(_ tool:StudioTool) throws -> PDFDocument {
            try options.render(StudioInput(tool,batch:tool == .calibration ? nil : batch))
        }
        try check(try result(.sets).pageCount == 15, "sets start on new sheets")
        try check(try result(.grid).pageCount == 2, "custom 2x2")
        options.columns = 3
        try check(try result(.grid).pageCount == 2, "custom 3x2")
        options.rows = 3
        try check(try result(.grid).pageCount == 1, "custom 3x3")
        try check(try result(.cover).pageCount == 9, "cover and directory")
        try check(try result(.stamp).pageCount == 7, "watermark and page numbers")
        options.pages = [.init(index:2,rotation:90),.init(index:nil),.init(index:2)]
        let edited = try result(.pages)
        try check(edited.pageCount == 3 && edited.page(at:0)?.rotation == 90, "page edit and blank")
        try check(try result(.size).pageCount == 7, "millimetre sizing")
        options.offsetX = 100
        try reject("outside paper") { _ = try result(.size) }
        try check(try result(.photo).pageCount == 7, "photo layout")
        try check(try result(.calibration).pageCount == 1, "calibration page")
        let task = TaskFile.capture(batch.entries.map(\.file),layout:.two)
        let row = HistoryItem(id:UUID(),time:Date(),name:"=1+2",pages:7,printer:"Test",task:task)
        try check(HistoryView.csv([row]).contains("'=1+2"), "safe history CSV")
        let saved = try JSONEncoder().encode(row)
        let old = try JSONDecoder().decode(HistoryItem.self, from:saved)
        try check(old.task?.items.count == 2 && old.task?.items.last?.copies == 2, "restore metadata")
        var file = batch.entries[0].file
        let journal = EditJournal()
        journal.save(EditState(files:[file],layout:.original))
        var rule = MatchRule()
        rule.value = file.url.pathExtension
        rule.copies = 3
        var second = rule
        second.copies = 8
        MatchRule.apply([rule,second],to:&file)
        try check(file.copies == 3,"first rule wins")
        journal.save(EditState(files:[file],layout:.two))
        try check(journal.undo()?.layout == .original && journal.redo()?.files.first?.copies == 3,"undo and redo")
        let invoice = InvoiceLine(index:0,text:"发票号码：12345678 开票日期 2026年12月01日 合计金额 ￥31.08")
        var rows = [invoice,invoice,InvoiceLine(index:2,text:"")]
        InvoiceLine.excludeRepeats(&rows)
        try check(invoice.amount == "31.08" && !invoice.date.isEmpty && rows.map(\.included) == [true,false,true],"invoice fields and duplicates")
    }

    @MainActor static func exerciseStudio(_ win:NSWindow, dir:URL, history:History) throws {
        UserDefaults.standard.set(true,forKey:"setupDone")
        NSApp.applicationIconImage = NSImage(contentsOfFile:CommandLine.arguments[1])
        win.setContentSize(NSSize(width:1180,height:730))
        win.center()
        win.makeKeyAndOrderFront(nil)
        let watch = FolderWatch()
        win.contentView = NSHostingView(rootView: Workspace(watcher:watch,history:history).frame(width:1280,height:810))
        win.setContentSize(NSSize(width:1280,height:810))
        win.center()
        pump(0.6)
        let sample = try QueueFile(dir.appendingPathComponent("文本.txt"))
        let image = try QueueFile(dir.appendingPathComponent("图片.png"))
        let pdf = try QueueFile(dir.appendingPathComponent("原件.pdf"))
        watch.delivery = [pdf,sample,image]
        history.clear()
        history.add("活动安排.pdf",pages:4,printer:"Office A4")
        history.add("签到表.xlsx",pages:2,printer:"Office A4")
        pump(0.5)
        func snapshot(_ name:String) throws {
            guard let view = win.contentView, let bitmap = view.bitmapImageRepForCachingDisplay(in:view.bounds) else { return }
            view.cacheDisplay(in:view.bounds,to:bitmap)
            if name == "grid" || name == "queue" {
                var blue = 0
                for x in stride(from: Int(Double(bitmap.pixelsWide)*0.56),to:bitmap.pixelsWide,by:5) {
                    for y in stride(from:bitmap.pixelsHigh/4,to:bitmap.pixelsHigh*3/4,by:5) {
                        if let color = bitmap.colorAt(x:x,y:y)?.usingColorSpace(.sRGB),
                           color.blueComponent - color.redComponent > 0.25 { blue += 1 }
                    }
                }
                try check(blue > 50,"nonempty blue test artwork in \(name) preview")
            }
            let folder = URL(fileURLWithPath:"artifacts/screens",isDirectory:true)
            try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:true)
            try bitmap.representation(using:.png,properties:[:])?.write(to:folder.appendingPathComponent(name+".png"))
        }
        try snapshot("queue")
        for tab in [Destination.templates,.history,.watch,.tools] {
            try click(tab.rawValue,window:win)
            try check(marker("active-"+tab.rawValue,in:win.contentView!) != nil,"workspace tab "+tab.rawValue)
            try snapshot(String(describing:tab))
        }
        try check(marker("跨文件拼版",in:win.contentView!) != nil, "open tool gallery")
        let batch = try PrintBatch([image,image,image,image])
        let input = try StudioInput(.grid,batch:batch)
        win.contentView = NSHostingView(rootView:StudioView(input:input,save:{_ in},send:{_ in}))
        pump(0.7)
        try check(marker("rendered",in:win.contentView!) != nil,"rendered imposition preview")
        try snapshot("grid")
    }
}
