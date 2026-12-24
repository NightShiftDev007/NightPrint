import SwiftUI

struct PrintPreset: Identifiable, Codable {
    let id: UUID
    let name: String
    let layout: String
    let copies: Int
    var mode: LayoutMode { LayoutMode(rawValue: layout) ?? .original }
}

struct Templates: View {
    @Environment(\.dismiss) private var dismiss
    @State private var presets = [PrintPreset]()
    @State private var failure: String?
    @State private var loaded = false
    @State private var name = ""
    @State var layout: LayoutMode
    @State var copies: Int
    let apply: (PrintPreset) -> Void

    private func save(_ values: [PrintPreset]) {
        do {
            try LocalData.store(JSONEncoder().encode(values), key: LocalData.templates)
            presets = values
        } catch { failure = error.localizedDescription }
    }
    private var title: String { name.trimmingCharacters(in: .whitespacesAndNewlines) }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                Text("打印模板").font(.headline)
                Spacer()
                Button("完成") { dismiss() }.keyboardShortcut(.cancelAction)
            }
            Text("模板保存在本机。应用时会更改整批排版和当前勾选文件的份数，选页范围保持不变。")
                .foregroundStyle(.secondary)
            HStack {
                TextField("模板名称", text: $name).textFieldStyle(.roundedBorder)
                Picker("排版", selection: $layout) {
                    ForEach(LayoutMode.allCases, id: \.self) { item in Text(item.rawValue).tag(item) }
                }.fixedSize()
                Stepper("\(copies) 份", value: $copies, in: 1...99).fixedSize()
                Button("保存模板") {
                    let item = PrintPreset(id: UUID(), name: title, layout: layout.rawValue, copies: copies)
                    save([item] + presets)
                    name = ""
                }.disabled(!loaded || title.isEmpty || presets.contains { $0.name == title })
            }
            if presets.isEmpty {
                Text("暂无模板").frame(maxWidth: .infinity, maxHeight: .infinity).foregroundStyle(.secondary)
            } else {
                List(presets) { item in
                    HStack {
                        Text(item.name).lineLimit(1)
                        Spacer()
                        Text("\(item.layout) · \(item.copies) 份").foregroundStyle(.secondary)
                        Button("应用") { apply(item); dismiss() }
                        Button("删除", role: .destructive) {
                            save(presets.filter { $0.id != item.id })
                        }
                    }
                }
            }
        }.padding().frame(width: 630, height: 400)
        .onAppear {
            do {
                if let data = try LocalData.load(LocalData.templates) {
                    presets = try JSONDecoder().decode([PrintPreset].self, from: data)
                }
                loaded = true
            } catch { failure = error.localizedDescription }
        }
        .modifier(ProblemAlert(message: $failure))
    }
}
