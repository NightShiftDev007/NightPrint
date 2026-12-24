import SwiftUI

struct FileBadge: View {
    let file: QueueFile
    var body: some View {
        let ext = file.url.pathExtension.lowercased()
        let color: Color = file.workbook != nil ? .green : ext == "pdf" ? .red : ["ppt", "pptx", "odp"].contains(ext) ? .orange : .blue
        Text(ext.uppercased()).font(.system(size: 9, weight: .bold, design: .rounded))
            .foregroundStyle(.white).frame(width: 36, height: 25)
            .background(color, in: RoundedRectangle(cornerRadius: 5))
    }
}

struct Dashboard: View {
    let files: [QueueFile]
    let layout: LayoutMode

    private func metric(_ name: String, value: String, detail: String, symbol: String, color: Color) -> some View {
        HStack {
            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 5) {
                    Circle().fill(color).frame(width: 7, height: 7)
                    Text(name).font(.caption).foregroundStyle(.secondary)
                }
                HStack(alignment: .firstTextBaseline, spacing: 6) {
                    Text(value).font(.system(size: 24, weight: .medium, design: .rounded)).monospacedDigit()
                    Text(detail).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                }
            }
            Spacer()
            Image(systemName: symbol).font(.system(size: 24, weight: .medium)).foregroundStyle(color)
        }.padding(.horizontal, 18).frame(maxWidth: .infinity)
    }

    var body: some View {
        let checked = files.filter(\.included).count
        let batch = try? PrintBatch(files)
        let valid = checked == 0 || batch != nil
        let pages = batch?.pageCount ?? 0
        let sides = layout.outputCount(pages)
        HStack(spacing: 0) {
            metric("已选文件", value: "\(checked)", detail: "/ \(files.count) 个", symbol: "doc.on.doc", color: .blue)
            Divider()
            metric("打印页数", value: valid ? "\(pages)" : "—", detail: valid ? "页 · 含份数" : "请核对选页", symbol: "doc.text", color: .purple)
            Divider()
            metric("排版后", value: valid ? "\(sides)" : "—", detail: "面", symbol: "square.grid.2x2", color: .orange)
            Divider()
            metric("预计用纸", value: valid ? "\(sides)" : "—", detail: valid ? "张 · 双面 \((sides+1)/2) 张" : "", symbol: "square.stack.3d.up", color: .green)
        }.frame(height: 66)
        .background(Color(nsColor: .controlBackgroundColor), in: RoundedRectangle(cornerRadius: 11))
        .overlay(RoundedRectangle(cornerRadius: 11).stroke(Color.secondary.opacity(0.16)))
        .padding(.horizontal, 12).padding(.bottom, 10)
    }
}
