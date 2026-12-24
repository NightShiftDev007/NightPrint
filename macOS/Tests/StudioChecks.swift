import AppKit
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
    }
}
