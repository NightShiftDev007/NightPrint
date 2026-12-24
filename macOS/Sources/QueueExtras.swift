import SwiftUI
import PDFKit

struct EditState: Equatable {
    let files: [QueueFile]
    let layout: LayoutMode
    static func == (a:Self,b:Self) -> Bool {
        guard a.layout == b.layout, a.files.count == b.files.count else { return false }
        return zip(a.files,b.files).allSatisfy { first, second in
            first.id == second.id && first.source === second.source && first.included == second.included &&
            first.range == second.range && first.copies == second.copies && first.rotation == second.rotation
        }
    }
}

final class EditJournal: ObservableObject {
    @Published private(set) var past = [EditState]()
    @Published private(set) var future = [EditState]()
    private var current = EditState(files:[],layout:.original)
    func save(_ state:EditState) {
        guard state != current else { return }
        past = Array((past + [current]).suffix(30))
        current = state
        future.removeAll()
    }
    func undo() -> EditState? {
        guard let state = past.popLast() else { return nil }
        future.append(current)
        current = state
        return state
    }
    func redo() -> EditState? {
        guard let state = future.popLast() else { return nil }
        past.append(current)
        current = state
        return state
    }
    func reset(_ state:EditState) {
        current = state
        past = []
        future = []
    }
}

struct MatchRule: Codable, Identifiable {
    enum Kind:String,CaseIterable,Codable { case name = "文件名包含", ext = "扩展名", folder = "文件夹包含", pages = "页数超过" }
    var id = UUID()
    var enabled = true
    var kind: Kind = .ext
    var value = ""
    var copies = 1
    var rotation = 0
    var skip = false
    var term:String { value.trimmingCharacters(in:.whitespacesAndNewlines) }
    var valid:Bool {
        !term.isEmpty && (kind != .pages || (Int(term) ?? -1) >= 0) && (1...99).contains(copies) && [0,90,180,270].contains(rotation)
    }
    func matches(_ file:QueueFile) -> Bool {
        guard enabled,valid else { return false }
        switch kind {
        case .name: return file.name.localizedCaseInsensitiveContains(term)
        case .ext: return file.url.pathExtension.lowercased() == term.lowercased().trimmingCharacters(in:CharacterSet(charactersIn:"."))
        case .folder: return file.url.deletingLastPathComponent().path.localizedCaseInsensitiveContains(term)
        case .pages: return file.source.pageCount > (Int(term) ?? Int.max)
        }
    }
    static func read() throws -> [MatchRule] {
        guard let data = try LocalData.load("data/rules.json") else { return [] }
        return try JSONDecoder().decode([MatchRule].self,from:data)
    }
    static func apply(_ rules:[MatchRule], to file:inout QueueFile) {
        guard let match = rules.first(where:{ $0.matches(file) }) else { return }
        file.copies = match.copies
        file.rotation = match.rotation
        if match.skip { file.included = false }
    }
}

struct RulesEditor: View {
    @Binding var files:[QueueFile]
    @State private var rules = [MatchRule]()
    @State private var errorText:String?
    @State private var confirm = false
    @State private var loaded = false
    @Environment(\.dismiss) private var dismiss
    private func save(apply:Bool) {
        do {
            guard loaded, rules.allSatisfy(\.valid) else { throw PrintIssue("请填写每条匹配条件，页数须为非负整数。") }
            try LocalData.store(JSONEncoder().encode(rules),key:"data/rules.json")
            if apply { for i in files.indices { MatchRule.apply(rules,to:&files[i]) } }
            dismiss()
        } catch { errorText = error.localizedDescription }
    }
    var body: some View {
        VStack(alignment:.leading,spacing:13) {
            HStack {
                Text("自动规则").font(.title2.bold())
                Spacer()
                Button("新增规则") { rules.append(MatchRule()) }
            }
            Text("手动添加文件时，从上到下只使用第一条匹配的规则。不会自动提交打印。").foregroundStyle(.secondary)
            ScrollView {
                ForEach($rules) { $rule in
                    HStack {
                        Toggle("启用",isOn:$rule.enabled).labelsHidden()
                        Picker("匹配",selection:$rule.kind) {
                            ForEach(MatchRule.Kind.allCases,id:\.self) { kind in Text(kind.rawValue).tag(kind) }
                        }.labelsHidden().frame(width:115)
                        TextField("条件",text:$rule.value)
                        Stepper("\(rule.copies) 份",value:$rule.copies,in:1...99).fixedSize()
                        Picker("旋转",selection:$rule.rotation) {
                            ForEach([0,90,180,270],id:\.self) { Text("\($0)°").tag($0) }
                        }.labelsHidden().frame(width:75)
                        Toggle("取消勾选",isOn:$rule.skip)
                        Button("上移") {
                            if let i = rules.firstIndex(where:{ $0.id == rule.id }), i > 0 { rules.swapAt(i,i-1) }
                        }.disabled(rule.id == rules.first?.id)
                        Button { let id = rule.id; rules.removeAll { $0.id == id } } label: { Image(systemName:"trash") }
                    }.padding(10).background(Color.secondary.opacity(0.07),in:RoundedRectangle(cornerRadius:8))
                }
            }
            HStack {
                Button("取消") { dismiss() }.keyboardShortcut(.cancelAction)
                Spacer()
                Button("保存并应用到当前队列") { confirm = true }.disabled(files.isEmpty || !loaded)
                Button("保存") { save(apply:false) }.disabled(!loaded).buttonStyle(.borderedProminent)
            }
        }.padding().frame(width:770,height:420)
        .onAppear { do { rules = try MatchRule.read(); loaded = true } catch { errorText = error.localizedDescription } }
        .confirmationDialog("将覆盖匹配文件的份数、旋转并应用取消勾选规则。",isPresented:$confirm,titleVisibility:.visible) {
            Button("应用规则") { save(apply:true) }
        }.modifier(ProblemAlert(message:$errorText))
    }
}

private struct Reader: NSViewRepresentable {
    let view: PDFView
    let document: PDFDocument
    func makeNSView(context:Context) -> PDFView {
        view.displayMode = .singlePage
        view.document = document
        view.autoScales = true
        return view
    }
    func updateNSView(_ nsView:PDFView,context:Context) {}
}

// Render static proofs directly from the same output PDF used by save and print.
// Interactive multi-page reading stays in PDFKit.
struct PaperProof: View {
    let document: PDFDocument
    @Binding var zoom: Double
    @State private var image: NSImage?
    var body: some View {
        GeometryReader { proxy in
            ZStack {
                Color(nsColor:.underPageBackgroundColor)
                if let image {
                    ScrollView([.horizontal,.vertical]) {
                        Image(nsImage:image).resizable().scaledToFit()
                            .frame(width:max(1,proxy.size.width-24)*zoom,height:max(1,proxy.size.height-24)*zoom)
                            .padding(12)
                    }
                } else { ProgressView() }
            }
        }.task(id:ObjectIdentifier(document)) {
            image = document.page(at:0)?.thumbnail(of:CGSize(width:1800,height:1800),for:.cropBox)
        }
    }
}

struct PreviewPane: View {
    let file: QueueFile
    let select: () -> Void
    let rotate: () -> Void
    @State private var reader = PDFView()
    @State private var page = 0
    @State private var scale = 1.0
    private var still: Bool { ["png","jpg","jpeg","heic"].contains(file.url.pathExtension.lowercased()) }
    var body: some View {
        VStack(spacing:0) {
            HStack {
                Text(file.name).lineLimit(1).truncationMode(.middle)
                Spacer()
                Button { if still { scale = max(1,scale/1.25) } else { reader.zoomOut(nil) } } label: { Image(systemName:"minus") }
                Text("\(Int(scale*100))%").monospacedDigit()
                Button { if still { scale = min(6,scale*1.25) } else { reader.zoomIn(nil) } } label: { Image(systemName:"plus") }
                Button { if still { scale = 1 } else { reader.autoScales = true } } label: { Image(systemName:"arrow.up.left.and.arrow.down.right") }.help("适合窗口")
                Button(action:rotate) { Image(systemName:"rotate.right") }.help("旋转输出，原件保持不变")
            }.padding(10).buttonStyle(.borderless)
            if still { PaperProof(document:file.source,zoom:$scale) }
            else {
                Reader(view:reader, document:file.source)
                .onReceive(NotificationCenter.default.publisher(for:.PDFViewPageChanged,object:reader)) { _ in
                    if let p = reader.currentPage { page = file.source.index(for:p) }
                }
                .onReceive(NotificationCenter.default.publisher(for:.PDFViewScaleChanged,object:reader)) { _ in scale = reader.scaleFactor }
            }
            HStack {
                Button("选页",action:select)
                Spacer()
                Button { reader.goToPreviousPage(nil) } label: { Image(systemName:"chevron.left") }.disabled(page == 0)
                Text("\(page+1) / \(file.source.pageCount)").monospacedDigit()
                Button { reader.goToNextPage(nil) } label: { Image(systemName:"chevron.right") }.disabled(page+1 >= file.source.pageCount)
                Spacer()
                Text(file.rotation == 0 ? "原始方向" : "输出旋转 \(file.rotation)°").foregroundStyle(.secondary)
            }.padding(12).buttonStyle(.borderless)
        }
    }
}
