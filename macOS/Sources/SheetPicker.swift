import SwiftUI

struct SheetPicker: View {
    let file: QueueFile
    let apply: (QueueFile) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var selection: Set<String>
    @State private var busy = false
    @State private var failure: String?

    init(file: QueueFile, apply: @escaping (QueueFile) -> Void) {
        self.file = file
        self.apply = apply
        _selection = State(initialValue: Set(file.workbook?.chosen ?? []))
    }

    private func finish() {
        busy = true
        Task { @MainActor in
            defer { busy = false }
            do {
                if let book = file.workbook, selection == Set(book.chosen) { apply(file) }
                else {
                    var replacement = file
                    let updated = try await QueueFile.read(file.url, sheets: Array(selection))
                    replacement.workbook = updated.workbook
                    replacement.source = updated.source
                    replacement.range = ""
                    apply(replacement)
                }
                dismiss()
            } catch { failure = error.localizedDescription }
        }
    }

    var body: some View {
        let names = file.workbook?.names ?? []
        VStack(alignment: .leading, spacing: 14) {
            Text("选择工作表").font(.title2.bold())
            Text(file.name).lineLimit(1).truncationMode(.middle)
            HStack {
                Text("已选 \(selection.count) / \(names.count) 张表").foregroundStyle(.secondary)
                Spacer()
                Button("全选") { selection = Set(names) }
                Button("全不选") { selection.removeAll() }
            }
            List(names, id: \.self) { name in
                Toggle(name, isOn: Binding(get: { selection.contains(name) }, set: { enabled in
                    if enabled { selection.insert(name) } else { selection.remove(name) }
                })).toggleStyle(.checkbox).testPoint(name)
            }
            Text("按原表顺序排版。更改工作表后会重新计算页数并重置该文件的页码范围。")
                .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            HStack {
                if busy { ProgressView().controlSize(.small); Text("正在排版…") }
                Spacer()
                Button("取消") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("确定") { finish() }.keyboardShortcut(.defaultAction).disabled(selection.isEmpty).testPoint("sheets-ok")
            }
        }.frame(width: 426, height: 392).padding(20).disabled(busy)
        .interactiveDismissDisabled(busy).modifier(ProblemAlert(message: $failure))
    }
}
