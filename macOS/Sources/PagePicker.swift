import PDFKit
import SwiftUI

struct PagePicker: View {
    let item: QueueFile
    let apply: (String) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var range: String
    @State private var empty = false

    init(item: QueueFile, apply: @escaping (String) -> Void) {
        self.item = item
        self.apply = apply
        _range = State(initialValue: item.range)
    }

    private var count: Int { item.source.pageCount }

    private func select(_ pages: [Int]) {
        empty = pages.isEmpty
        range = QueueFile.compactRange(pages)
    }

    var body: some View {
        let pages: [Int]? = empty ? [] : (try? QueueFile.pages(range, count: count))
        let positions = Dictionary(uniqueKeysWithValues: (pages ?? []).enumerated().map { ($0.element, $0.offset + 1) })
        VStack(spacing: 0) {
            HStack {
                Text("选页").font(.title2.bold())
                Text(item.name).lineLimit(1).truncationMode(.middle).foregroundStyle(.secondary)
                Spacer()
                Text("已选 \(positions.count) / \(count) 页").monospacedDigit()
            }.padding()
            HStack {
                Button("全选") { select(Array(0..<count)) }
                Button("全不选") { select([]) }
                Button("奇数页") { select(Array(stride(from: 0, to: count, by: 2))) }
                Button("偶数页") { select(Array(stride(from: 1, to: count, by: 2))) }.disabled(count < 2)
                Button("反选") { select((0..<count).filter { positions[$0] == nil }) }.disabled(pages == nil)
                Button("倒序") { select(Array((pages ?? []).reversed())) }.disabled(positions.count < 2)
                Spacer()
                Text("蓝色数字为输出顺序").foregroundStyle(.secondary)
            }.padding([.horizontal, .bottom])
            Divider()
            ScrollView {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 128), spacing: 12)], spacing: 12) {
                    ForEach(0..<count, id: \.self) { index in
                        Button {
                            var next = pages ?? []
                            if let offset = next.firstIndex(of: index) { next.remove(at: offset) }
                            else { next.append(index) }
                            select(next)
                        } label: {
                            PageTile(source: item.source, index: index, position: positions[index])
                        }.buttonStyle(.plain)
                    }
                }.padding()
            }.background(Color(nsColor: .underPageBackgroundColor))
            Divider()
            HStack {
                TextField(empty ? "尚未选择页面" : "全部页，例如 1,3-5", text: Binding(
                    get: { range }, set: { range = $0; empty = false }
                )).textFieldStyle(.roundedBorder)
                if pages == nil { Text("页码无效").foregroundStyle(.orange) }
                Button("取消") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("应用选页") {
                    guard let pages, !pages.isEmpty else { return }
                    apply(pages == Array(0..<count) ? "" : QueueFile.compactRange(pages))
                    dismiss()
                }.keyboardShortcut(.defaultAction).disabled(positions.isEmpty)
            }.padding()
        }.frame(width: 790, height: 548)
    }
}

private struct PageTile: View {
    let source: PDFDocument
    let index: Int
    let position: Int?
    @State private var thumbnail: NSImage?

    var body: some View {
        VStack {
            ZStack(alignment: .topTrailing) {
                Color(nsColor: .controlBackgroundColor)
                if let thumbnail {
                    Image(nsImage: thumbnail).resizable().scaledToFit()
                        .frame(maxWidth: .infinity, maxHeight: .infinity).padding(6)
                }
                if let position {
                    Text(String(position)).monospacedDigit().bold().padding(.horizontal, 6).padding(.vertical, 3)
                        .foregroundStyle(.white).background(Color.accentColor, in: Capsule()).padding(6)
                }
            }
            .frame(height: 146)
            .clipShape(RoundedRectangle(cornerRadius: 8))
            .overlay(RoundedRectangle(cornerRadius: 8).stroke(position == nil ? Color.clear : Color.accentColor, lineWidth: 2))
            Text("第 \(index + 1) 页").monospacedDigit()
        }
        .task {
            await Task.yield()
            guard !Task.isCancelled, thumbnail == nil else { return }
            thumbnail = source.page(at: index)?.thumbnail(of: CGSize(width: 260, height: 292), for: .cropBox)
        }
        .onDisappear { thumbnail = nil }
    }
}
