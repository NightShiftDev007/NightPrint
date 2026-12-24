import SwiftUI

struct PrintPreset: Identifiable, Codable {
    let id: UUID
    let name: String
    let layout: String
    let copies: Int
    var mode: LayoutMode { LayoutMode(rawValue: layout) ?? .original }
}

struct Templates: View {
    let back: () -> Void
    @State private var presets = [PrintPreset]()
    @State private var failure: String?
    @State private var loaded = false
    @State private var name = ""
    @State private var pendingDelete: PrintPreset?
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
                Text("打印模板").font(.title.bold())
                Spacer()
                Button("返回队列") { back() }.keyboardShortcut(.cancelAction)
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
            Text("常用排版").font(.headline)
            HStack(spacing:10) {
                ForEach(LayoutMode.allCases,id:\.self) { mode in
                    Button { layout = mode } label: {
                        VStack(alignment:.leading,spacing:8) {
                            Image(systemName:mode == .booklet ? "book" : mode.slots == 4 ? "square.grid.2x2" : mode.slots == 2 ? "rectangle.split.2x1" : "doc")
                                .font(.title2).foregroundStyle(Color.accentColor)
                            Text(mode.rawValue).fontWeight(.medium)
                        }.padding(14).frame(maxWidth:.infinity,alignment:.leading)
                        .background(Color(nsColor:.controlBackgroundColor),in:RoundedRectangle(cornerRadius:10))
                        .overlay(RoundedRectangle(cornerRadius:10).stroke(layout == mode ? Color.accentColor : Color.secondary.opacity(0.2)))
                    }.buttonStyle(.plain)
                }
            }
            HStack {
                Text("我的模板").font(.headline)
                Spacer()
                Button("应用当前排版与份数") {
                    apply(PrintPreset(id:UUID(),name:layout.rawValue,layout:layout.rawValue,copies:copies))
                    back()
                }.buttonStyle(.borderedProminent)
            }
            if presets.isEmpty {
                Text("选择上方排版和份数，输入名称后即可保存常用模板。").frame(maxWidth: .infinity, maxHeight: .infinity).foregroundStyle(.secondary)
            } else {
                List(presets) { item in
                    HStack {
                        Text(item.name).lineLimit(1)
                        Spacer()
                        Text("\(item.layout) · \(item.copies) 份").foregroundStyle(.secondary)
                        Button("应用") { apply(item); back() }
                        Button("删除", role: .destructive) {
                            pendingDelete = item
                        }
                    }
                }
            }
        }.padding(22)
        .onAppear {
            do {
                if let data = try LocalData.load(LocalData.templates) {
                    presets = try JSONDecoder().decode([PrintPreset].self, from: data)
                }
                loaded = true
            } catch { failure = error.localizedDescription }
        }
        .alert("删除这个打印模板？",isPresented:Binding(get:{ pendingDelete != nil },set:{ if !$0 { pendingDelete = nil } }),presenting:pendingDelete) { item in
            Button("取消",role:.cancel) {}
            Button("删除",role:.destructive) { save(presets.filter { $0.id != item.id }) }
        } message: { item in Text(item.name) }
        .modifier(ProblemAlert(message: $failure))
    }
}
