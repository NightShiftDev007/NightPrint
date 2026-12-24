import Foundation
import PDFKit

extension Check {
    // 只在临时目录生成两个可见表、一个隐藏表，不使用真实的用户文档。
    static func workbook(_ dir: URL, name: String) throws -> URL {
        let root = dir.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: false)
        let ns = "http://schemas.openxmlformats.org/"
        let r = ns + "officeDocument/2006/relationships"
        let s = ns + "spreadsheetml/2006/main"
        let t = "application/vnd.openxmlformats-officedocument.spreadsheetml."
        func put(_ path: String, _ body: String) throws {
            let url = root.appendingPathComponent(path)
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try body.write(to: url, atomically: true, encoding: .utf8)
        }
        let names = ["首页", "明细 &amp; 备注", "隐藏"]
        let rows = ["FIRST", "SECOND", "PRIVATE"]
        let indices = 1...3
        let types = indices.map { "<Override PartName=\"/xl/worksheets/sheet\($0).xml\" ContentType=\"\(t)worksheet+xml\"/>" }.joined()
        try put("[Content_Types].xml", """
        <Types xmlns="\(ns)package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="\(t)sheet.main+xml"/>\(types)</Types>
        """)
        try put("_rels/.rels", """
        <Relationships xmlns="\(ns)package/2006/relationships"><Relationship Id="rId1" Type="\(r)/officeDocument" Target="xl/workbook.xml"/></Relationships>
        """)
        let rels = indices.map { "<Relationship Id=\"rId\($0)\" Type=\"\(r)/worksheet\" Target=\"worksheets/sheet\($0).xml\"/>" }.joined()
        try put("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"\(ns)package/2006/relationships\">\(rels)</Relationships>")
        let sheets = indices.map { "<sheet name=\"\(names[$0-1])\" sheetId=\"\($0)\" state=\"\($0 == 3 ? "hidden" : "visible")\" r:id=\"rId\($0)\"/>" }.joined()
        try put("xl/workbook.xml", "<workbook xmlns=\"\(s)\" xmlns:r=\"\(r)\"><bookViews><workbookView activeTab=\"0\"/></bookViews><sheets>\(sheets)</sheets></workbook>")
        for i in indices {
            try put("xl/worksheets/sheet\(i).xml", """
            <worksheet xmlns="\(s)"><sheetData><row r="1"><c r="A1" t="inlineStr"><is><t>\(rows[i-1])</t></is></c></row></sheetData></worksheet>
            """)
        }
        let url = dir.appendingPathComponent(name + ".xlsx")
        try Office.process("/usr/bin/zip", args: ["-q", "-r", url.path, "."], root: root)
        return url
    }

    static func checkWorkbooks(_ dir: URL) throws {
        let file = try workbook(dir, name: "表格 A")
        let before = try Data(contentsOf: file)
        let sheets = try Office.select(nil, in: file)
        try check(sheets.names == ["首页", "明细 & 备注"], "workbook visible tabs")
        try reject("hidden sheet") { _ = try Office.select(["隐藏"], in: file) }
        if FileManager.default.isExecutableFile(atPath: Office.executable.path) {
            let second = try QueueFile(file, sheets: ["明细 & 备注"])
            let first = try QueueFile(workbook(dir, name: "表格 B"), sheets: ["首页"])
            let pdf = try PrintBatch([second, first]).compose()
            try check(pdf.pageCount == 2, "one sheet per workbook")
            try check(pdf.page(at: 0)?.string?.contains("SECOND") == true && pdf.page(at: 1)?.string?.contains("FIRST") == true,
                      "LibreOffice ordered selection")
            try check(try Data(contentsOf: file) == before, "original workbook unchanged")
        } else if ProcessInfo.processInfo.environment["CI"] == "true" {
            throw PrintIssue("LibreOffice missing on CI")
        }
    }
}
