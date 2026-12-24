import Foundation
import PDFKit

// 所有索引均指向选页、复制、旋转和拼版之后的成品。nil 表示为双面补的空白背面。
struct OutputPlan: Equatable {
    enum Mode: String, CaseIterable {
        case proof = "试打"
        case resume = "续打"
        case range = "补打"
        case duplex = "手动双面"
    }

    var mode = Mode.proof
    var start = 1
    var range = ""
    var backs = false
    var reverseBacks = false
    var rotateBacks = false

    var label: String {
        mode == .duplex ? (backs ? "手动双面 · 背面" : "手动双面 · 正面") : mode.rawValue
    }

    func indices(count: Int) throws -> [Int?] {
        guard count > 0 else { throw PrintIssue("没有输出页。") }
        switch mode {
        case .proof, .resume:
            guard (1...count).contains(start) else { throw PrintIssue("请填写 1 到 \(count) 之间的输出页码。") }
            if mode == .proof { return [start - 1] }
            return (start - 1..<count).map { $0 }
        case .range:
            guard !range.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                throw PrintIssue("请填写要补打的输出页码。")
            }
            return try QueueFile.pages(range, count: count).map { $0 }
        case .duplex:
            guard count >= 2 else { throw PrintIssue("手动双面至少需要两个输出页。") }
            var sides: [Int?] = stride(from: 0, to: count, by: 2).map { front in
                if !backs { return front }
                return front + 1 < count ? front + 1 : nil
            }
            if backs && reverseBacks { sides.reverse() }
            return sides
        }
    }

    func document(from source: PDFDocument) throws -> PDFDocument {
        let result = PDFDocument()
        let failed = PrintIssue("读取输出页失败，请返回队列检查原件。")
        for index in try indices(count: source.pageCount) {
            let page: PDFPage
            if let index {
                guard let copy = source.page(at: index)?.copy() as? PDFPage else { throw failed }
                page = copy
            } else {
                guard let front = source.page(at: source.pageCount - 1) else { throw failed }
                page = PDFPage()
                page.setBounds(front.bounds(for: .mediaBox), for: .mediaBox)
                page.setBounds(front.bounds(for: .cropBox), for: .cropBox)
                page.rotation = front.rotation
            }
            if mode == .duplex && backs && rotateBacks { page.rotation = (page.rotation + 180) % 360 }
            result.insert(page, at: result.pageCount)
        }
        return result
    }
}

extension PrintBatch {
    // 只在全部文件生成成功后才显示结果目录。同名原件用队列序号区分，已有目录不合并。
    func exportSeparately(into parent: URL, layout: LayoutMode) throws -> URL {
        let fm = FileManager.default
        let staging = parent.appendingPathComponent(".nightprint-\(UUID().uuidString)", isDirectory: true)
        try fm.createDirectory(at: staging, withIntermediateDirectories: false)
        do {
            for (index, entry) in entries.enumerated() {
                try autoreleasepool {
                    let batch = try PrintBatch([entry.file])
                    let document = try layout.render(batch.compose())
                    var stem = entry.file.url.deletingPathExtension().lastPathComponent
                    while stem.utf8.count > 210 { stem.removeLast() }
                    let name = String(format: "%03d", index + 1) + " - " + stem + ".pdf"
                    try exportPDF(document, to: staging.appendingPathComponent(name), sources: [entry.file.url])
                }
            }
            var number = 1
            while true {
                let name = number == 1 ? "NightPrint" : "NightPrint \(number)"
                let folder = parent.appendingPathComponent(name, isDirectory: true)
                if !fm.fileExists(atPath: folder.path) {
                    try fm.moveItem(at: staging, to: folder)
                    return folder
                }
                number += 1
            }
        } catch {
            try? fm.removeItem(at: staging)
            throw error
        }
    }
}
