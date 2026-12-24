import SwiftUI
import PDFKit
import UniformTypeIdentifiers

@main
struct NightPrintApp: App {
    var body: some Scene {
        Window("NightPrint", id: "queue") {
            Workspace().frame(minWidth: 930, minHeight: 575)
        }
        .defaultSize(width: 1160, height: 735)
    }
}

struct DocumentPreview: NSViewRepresentable {
    let document: PDFDocument
    func makeNSView(context: Context) -> PDFView {
        let view = PDFView()
        view.displayMode = .singlePageContinuous
        view.displaysPageBreaks = true
        view.autoScales = true
        return view
    }

    func updateNSView(_ view: PDFView, context: Context) {
        if view.document !== document {
            view.document = document
            view.autoScales = true
        }
    }
}

struct Workspace: View {
    @State private var files = [QueueFile]()
    @State private var selected: UUID?
    @State private var message: String?
    @State private var preview: PDFDocument?
    @State private var confirmClear = false
    @State private var dropping = false

    private var selectedFile: QueueFile? {
        files.first { $0.id == selected }
    }

    private func add(_ urls: [URL]) {
        var errors = [String]()
        for url in urls {
            let resolved = url.standardizedFileURL.resolvingSymlinksInPath()
            if let existing = files.first(where: { $0.url == resolved }) {
                selected = existing.id
                continue
            }
            do {
                let item = try QueueFile(resolved)
                files.append(item)
                selected = item.id
            } catch { errors.append("\(url.lastPathComponent) · \(error.localizedDescription)") }
        }
        if !errors.isEmpty {
            message = errors.prefix(5).joined(separator: "\n") + (errors.count > 5 ? "\n另有 \(errors.count - 5) 个文件无法添加。" : "")
        }
    }

    private func chooseFiles() {
        let panel = NSOpenPanel()
        panel.allowsMultipleSelection = true
        panel.canChooseDirectories = false
        panel.allowedContentTypes = [.pdf, .png, .jpeg, .heic]
        panel.prompt = "添加到队列"
        if panel.runModal() == .OK { add(panel.urls) }
    }

    private func move(_ id: UUID, _ delta: Int) {
        guard let index = files.firstIndex(where: { $0.id == id }), files.indices.contains(index + delta) else { return }
        files.swapAt(index, index + delta)
        selected = id
    }

    private func remove(_ id: UUID) {
        guard let index = files.firstIndex(where: { $0.id == id }) else { return }
        files.remove(at: index)
        if selected == id { selected = files.isEmpty ? nil : files[min(index, files.count - 1)].id }
    }

    private func perform(_ work: () throws -> Void) {
        do { try work() } catch { message = error.localizedDescription }
    }

    private func save(_ document: PDFDocument) throws {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.pdf]
        panel.nameFieldStringValue = "NightPrint.pdf"
        panel.prompt = "导出"
        if panel.runModal() == .OK, let url = panel.url {
            try exportPDF(document, to: url, sources: files.map(\.url))
            NSWorkspace.shared.activateFileViewerSelecting([url])
        }
    }

    @ViewBuilder private func actions(_ document: @escaping () throws -> PDFDocument) -> some View {
        Button { perform { try save(document()) } } label: {
            Label("导出 PDF", systemImage: "square.and.arrow.up")
        }.keyboardShortcut("s")
        Button {
            perform {
                let job = try printOperation(for: document())
                _ = job.run()
            }
        } label: {
            Label("打印…", systemImage: "printer.fill")
        }.buttonStyle(.borderedProminent).keyboardShortcut("p")
    }

    private func row(_ file: Binding<QueueFile>) -> some View {
        let item = file.wrappedValue
        return VStack(alignment: .leading, spacing: 9) {
            HStack(spacing: 9) {
                Toggle("打印 \(item.name)", isOn: file.included).labelsHidden()
                Image(systemName: item.url.pathExtension.lowercased() == "pdf" ? "doc.richtext" : "photo")
                    .foregroundStyle(Color.accentColor)
                Text(item.name).fontWeight(.medium).lineLimit(1).truncationMode(.middle).help(item.url.path)
                Spacer()
                Text("\(item.source.pageCount) 页").foregroundStyle(.secondary)
            }
            HStack(spacing: 10) {
                TextField("全部页，例如 1,3-5", text: file.range)
                    .textFieldStyle(.roundedBorder).frame(maxWidth: 190)
                    .help("留空打印全部页，按输入顺序打印，重复页码仅取一次")
                Stepper("\(item.copies) 份", value: file.copies, in: 1...99).fixedSize()
                Spacer()
                Button { move(item.id, -1) } label: { Image(systemName: "arrow.up") }
                    .disabled(files.first?.id == item.id).help("上移")
                Button { move(item.id, 1) } label: { Image(systemName: "arrow.down") }
                    .disabled(files.last?.id == item.id).help("下移")
                Button { remove(item.id) } label: { Image(systemName: "xmark.circle") }.help("移出队列")
            }.padding(.leading, 24).buttonStyle(.borderless)
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 9).fill(Color(nsColor: .controlBackgroundColor)))
        .overlay(RoundedRectangle(cornerRadius: 9).stroke(item.id == selected ? Color.accentColor : Color.secondary.opacity(0.2)))
        .contentShape(Rectangle()).onTapGesture { selected = item.id }
    }

    private var queue: some View {
        VStack(spacing: 0) {
            HStack {
                Text("文件队列").font(.headline)
                Text("\(files.count)").monospacedDigit().foregroundStyle(.secondary)
                Spacer()
                Button("清空") { confirmClear = true }.disabled(files.isEmpty)
                Button { chooseFiles() } label: { Label("添加文件", systemImage: "plus") }.keyboardShortcut("o")
            }.padding()
            Divider()
            if files.isEmpty {
                VStack(spacing: 14) {
                    Image(systemName: "tray.and.arrow.down").font(.system(size: 38)).foregroundStyle(Color.accentColor)
                    Text("将文件拖到这里").font(.title3.bold())
                    Text("PDF、JPEG、PNG 或 HEIC").foregroundStyle(.secondary)
                    Button("选择文件…") { chooseFiles() }
                }.frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView {
                    LazyVStack(spacing: 8) {
                        ForEach($files) { file in row(file) }
                    }.padding(12)
                }
            }
        }
        .frame(minWidth: 475, idealWidth: 550)
    }

    private var detail: some View {
        VStack(spacing: 0) {
            HStack {
                Text("原件预览").font(.headline)
                Spacer()
                Text(selectedFile?.name ?? "").lineLimit(1).truncationMode(.middle).foregroundStyle(.secondary)
            }.padding()
            Divider()
            if let file = selectedFile {
                DocumentPreview(document: file.source)
            } else {
                Text("添加文件后，在这里查看原件").foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            }
        }.frame(minWidth: 355)
    }

    private var footer: some View {
        let plan = Result { try PrintBatch(files) }
        return HStack(spacing: 14) {
            switch plan {
            case .success(let batch):
                Text("已选 \(batch.entries.count) 个文件 · 共 \(batch.pageCount) 页").fontWeight(.medium).monospacedDigit()
                Spacer()
                Button("整批预览") { perform { preview = try batch.compose() } }
                actions { try batch.compose() }
            case .failure(let error):
                Text(files.isEmpty ? "添加文件后可预览、导出或打印" : error.localizedDescription)
                    .foregroundStyle(files.contains(where: { $0.included }) ? Color.orange : Color.secondary)
                Spacer()
                Button("整批预览") {}.disabled(true)
                Button("导出 PDF") {}.disabled(true)
                Button("打印…") {}.disabled(true)
            }
        }.padding()
    }

    var body: some View {
        VStack(spacing: 0) {
            HSplitView { queue; detail }
            Divider()
            footer
        }
        .overlay(RoundedRectangle(cornerRadius: 10).stroke(dropping ? Color.accentColor : .clear, lineWidth: 4).allowsHitTesting(false))
        .dropDestination(for: URL.self) { urls, _ in
            guard !urls.isEmpty, preview == nil else { return false }
            add(urls)
            return true
        } isTargeted: { dropping = $0 }
        .onOpenURL { url in if preview == nil { add([url]) } }
        .confirmationDialog("清空队列？原文件将保留。", isPresented: $confirmClear, titleVisibility: .visible) {
            Button("清空队列", role: .destructive) { files.removeAll(); selected = nil }
            Button("取消", role: .cancel) {}
        }
        .sheet(isPresented: Binding(get: { preview != nil }, set: { if !$0 { preview = nil } })) {
            if let document = preview {
                VStack(spacing: 0) {
                    HStack(spacing: 12) {
                        Button("返回队列") { preview = nil }.keyboardShortcut(.cancelAction)
                        Text("整批预览 · \(document.pageCount) 页").font(.headline)
                        Spacer()
                        actions { document }
                    }.padding()
                    DocumentPreview(document: document)
                }.frame(minWidth: 760, minHeight: 520)
                .modifier(ProblemAlert(message: $message))
            }
        }
        .modifier(ProblemAlert(message: Binding(get: { preview == nil ? message : nil }, set: { message = $0 })))
    }
}

struct ProblemAlert: ViewModifier {
    @Binding var message: String?
    func body(content: Content) -> some View {
        content.alert("NightPrint", isPresented: Binding(get: { message != nil }, set: { if !$0 { message = nil } })) {
            Button("好") { message = nil }
        } message: { Text(message ?? "") }
    }
}
