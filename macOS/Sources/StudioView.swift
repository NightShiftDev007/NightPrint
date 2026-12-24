import SwiftUI
import PDFKit

enum Destination: String, CaseIterable {
    case queue = "批量打印", tools = "打印工具箱", templates = "打印模板", history = "打印历史", watch = "文件夹监视"
}

struct ToolGallery: View {
    let query: String
    let count: Int
    let add: () -> Void
    let back: () -> Void
    let open: (StudioTool) -> Void
    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                VStack(alignment: .leading) {
                    Text("打印工具箱").font(.title.bold())
                    Text("已选 \(count) 个文件 · 排版只修改副本").foregroundStyle(.secondary)
                }
                Spacer()
                Button("添加文件…", action:add)
                Button("返回队列", action:back)
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    section("打印与排版", .blue, 0..<8)
                    section("办公工具", .purple, 8..<17)
                    section("设备与管理", .green, 17..<21)
                    if !StudioTool.allCases.contains(where: matches) { Text("没有找到匹配的工具") }
                }
            }
        }.padding(20)
    }
    func matches(_ tool: StudioTool) -> Bool {
        query.isEmpty || (tool.rawValue+tool.details.1).localizedCaseInsensitiveContains(query)
    }
    @ViewBuilder func section(_ name:String, _ tint:Color, _ range:Range<Int>) -> some View {
        let tools = StudioTool.allCases[range].filter(matches)
        if !tools.isEmpty {
            Text(name).foregroundStyle(.secondary).font(.headline)
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(),spacing:10),count:4),spacing:10) {
                ForEach(tools) { tool in
                    Button { open(tool) } label: {
                        HStack(spacing: 11) {
                            Image(systemName: tool.details.0).font(.title3).foregroundStyle(tint)
                                .frame(width:36,height:36).background(tint.opacity(0.1),in:RoundedRectangle(cornerRadius:8))
                            VStack(alignment:.leading,spacing:4) {
                                Text(tool.rawValue).font(.headline)
                                Text(tool.details.1).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                            }
                            Spacer(minLength: 0)
                        }.padding(.horizontal,12).frame(maxWidth:.infinity,minHeight:72)
                        .background(Color(nsColor:.controlBackgroundColor),in:RoundedRectangle(cornerRadius:10))
                        .overlay(RoundedRectangle(cornerRadius:10).stroke(Color.secondary.opacity(0.18)))
                        .contentShape(Rectangle())
                    }.buttonStyle(.plain).testPoint(tool.rawValue)
                }
            }
        }
    }
}

struct StudioView: View {
    let input: StudioInput
    let save: (PDFDocument) throws -> Void
    let send: (PDFDocument) throws -> Void
    @State private var options: StudioOptions
    @State private var ready: StudioOptions?
    @State private var output: PDFDocument?
    @State private var error: String?
    @State private var status: String?
    @State private var zoom = 1.0
    @Environment(\.dismiss) private var dismiss
    init(input: StudioInput, save: @escaping (PDFDocument) throws -> Void, send: @escaping (PDFDocument) throws -> Void) {
        self.input = input
        self.save = save
        self.send = send
        var initial = StudioOptions()
        if input.tool == .pages { initial.pages = (0..<input.source.pageCount).map { StudioOptions.Page(index:$0) } }
        _options = State(initialValue:initial)
    }
    private var current: PDFDocument? { ready == options ? output : nil }
    var body: some View {
        VStack(spacing:0) {
            HStack {
                Button("返回") { dismiss() }.keyboardShortcut(.cancelAction)
                Text(input.tool.rawValue).font(.headline)
                Spacer()
                if let current {
                    Text("输出 \(current.pageCount) 页")
                    if current.pageCount == 1 {
                        Button(zoom == 1 ? "放大" : "适合窗口") { zoom = zoom == 1 ? 2 : 1 }
                    }
                    Button("导出 PDF") { do { try save(current) } catch { self.error = error.localizedDescription } }
                    Button("打印…") { do { try send(current) } catch { self.error = error.localizedDescription } }
                        .buttonStyle(.borderedProminent)
                }
            }.padding()
            Divider()
            HStack(spacing:0) {
                VStack(alignment:.leading,spacing:14) {
                    controls
                    Spacer(minLength:0)
                    Text("操作仅影响本次成品，返回后不改动原件和队列。").font(.caption).foregroundStyle(.secondary)
                }.padding().frame(width:310)
                Divider()
                ZStack {
                    Color(nsColor:.underPageBackgroundColor)
                    if let current {
                        Group {
                            if current.pageCount == 1 { PaperProof(document:current,zoom:$zoom) }
                            else { DocumentPreview(document:current) }
                        }.testPoint("rendered")
                    }
                    else if let status { Text(status).foregroundStyle(.orange) }
                    else { ProgressView() }
                }
            }
        }.frame(width:900,height:556)
        .background(Color(nsColor:.windowBackgroundColor))
        .modifier(ProblemAlert(message:$error))
        .task(id: options) {
            let request = options
            status = nil
            do {
                try await Task.sleep(nanoseconds:180_000_000)
                try Task.checkCancellation()
                output = try request.render(input)
                ready = request
            } catch is CancellationError { return }
            catch { ready = nil; status = error.localizedDescription }
        }
    }

    @ViewBuilder private var controls: some View {
        switch input.tool {
        case .sets:
            Stepper("整套份数   \(options.sets)",value:$options.sets,in:1...99)
            Toggle("每套从正面起印",isOn:$options.front)
            Text("每套保留队列中的各文件份数。正面起印会在奇数页的两套之间补一个空白面，适用于双面打印。")
        case .grid,.size,.photo:
            if input.tool == .grid {
                Stepper("列数   \(options.columns)",value:$options.columns,in:1...6)
                Stepper("行数   \(options.rows)",value:$options.rows,in:1...6)
            }
            if input.tool == .photo {
                Picker("照片规格",selection:$options.photo) {
                    ForEach(StudioOptions.sizes.indices,id:\.self) { i in
                        let size = StudioOptions.sizes[i]
                        Text("\(size.0)  \(size.1) × \(size.2) mm").tag(i)
                    }
                }
                Text("每张原稿居中裁切，重复铺满一张 A4。")
            }
            if input.tool == .size {
                Stepper("宽度   \(options.width) mm",value:$options.width,in:5...210)
                Stepper("高度   \(options.height) mm",value:$options.height,in:5...297)
                Stepper("向右偏移   \(options.offsetX) mm",value:$options.offsetX,in:-100...100)
                Stepper("向下偏移   \(options.offsetY) mm",value:$options.offsetY,in:-145...145)
            } else {
                Stepper("间距   \(options.gap) mm",value:$options.gap,in:0...15)
            }
            if input.tool != .photo { Toggle("居中裁切填满",isOn:$options.fit) }
            Toggle("显示裁切线",isOn:$options.guides)
            Text("打印时请选择 A4、实际大小，每张 1 页。").foregroundStyle(.secondary)
        case .stamp:
            TextField("水印文字",text:$options.watermark)
            Text("不透明度 \(Int(options.alpha))%")
            Slider(value:$options.alpha,in:5...90)
            Toggle("平铺水印",isOn:$options.repeatMark)
            Toggle("添加连续页码",isOn:$options.numbers)
            Text("水印用于标记用途，不能遮盖敏感信息。").foregroundStyle(.secondary)
        case .cover:
            TextField("封面标题",text:$options.title)
            Toggle("添加文件目录",isOn:$options.directory)
            Text("目录按文件顺序编排，页码已计入封面和目录。")
        case .pages:
            HStack {
                Button("倒序") { options.pages.reverse() }
                Button("追加空白") { options.pages.append(.init(index:nil)) }
                Button("还原") { options.pages = (0..<input.source.pageCount).map { .init(index:$0) } }
            }
            List {
                ForEach(Array(options.pages.enumerated()),id:\.element.id) { i,page in
                    HStack {
                        Text(page.index.map { "原 \($0+1)" } ?? "空白")
                        Spacer()
                        if page.rotation != 0 { Text("\(page.rotation)°").font(.caption) }
                        Button { options.pages.swapAt(i,i-1) } label: { Image(systemName:"arrow.up") }.disabled(i==0).help("上移")
                        Button { options.pages.swapAt(i,i+1) } label: { Image(systemName:"arrow.down") }.disabled(i+1>=options.pages.count).help("下移")
                        Button { options.pages[i].rotation = (page.rotation+90)%360 } label: { Image(systemName:"rotate.right") }.help("旋转")
                        Button { options.pages.insert(.init(index:page.index, rotation:page.rotation),at:i+1) } label: { Image(systemName:"doc.on.doc") }.help("复制")
                        Button { options.pages.remove(at:i) } label: { Image(systemName:"trash") }.help("移除")
                    }.buttonStyle(.borderless)
                }
            }
        default:
            Text("用 A4 纸按实际大小打印，测量方框边长，核对进纸方向。")
        }
    }
}
