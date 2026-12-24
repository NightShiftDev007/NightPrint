import SwiftUI
import PDFKit

struct ToolboxInput: Identifiable {
    let id = UUID()
    let document: PDFDocument
    let layout: LayoutMode
    let fileCount: Int
    let hiddenCount: Int
    var initial: OutputPlan.Mode = .proof
}

struct ToolboxView: View {
    let input: ToolboxInput
    let save: (PDFDocument) throws -> Void
    let submit: (PDFDocument, String) throws -> Bool

    @Environment(\.dismiss) private var dismiss
    @State private var plan: OutputPlan
    init(input: ToolboxInput, save: @escaping (PDFDocument) throws -> Void, submit: @escaping (PDFDocument, String) throws -> Bool) {
        self.input = input
        self.save = save
        self.submit = submit
        _plan = State(initialValue: OutputPlan(mode: input.initial))
    }
    @State private var rendered: OutputPlan?
    @State private var output: PDFDocument?
    @State private var errorText: String?
    @State private var pageError: String?
    @State private var backConfirmed = false
    @State private var notice: String?
    private var count: Int { input.document.pageCount }

    private var summary: String {
        guard let pages = try? plan.indices(count: count) else { return "" }
        let numbers = pages.prefix(10).map { index in index.map { String($0 + 1) } ?? "空白" }
        return numbers.joined(separator: "、") + (pages.count > 10 ? "…" : "")
    }

    @ViewBuilder private var options: some View {
        switch plan.mode {
        case .proof, .resume:
            Text(plan.mode == .proof ? "试打第几页" : "从第几页继续（含此页）").font(.headline)
            HStack {
                TextField("页码", text: Binding(get: { plan.start == 0 ? "" : String(plan.start) }, set: {
                    plan.start = Int($0) ?? 0
                })).textFieldStyle(.roundedBorder).frame(width: 75)
                Stepper("调整页码", value: $plan.start, in: 1...count).labelsHidden()
                Text("共 \(count) 页").foregroundStyle(.secondary)
            }
            Text(plan.mode == .proof ? "仅取一面。若这一面排了多页原稿，它们会一起输出。" : "请按实际出纸核对起点。已送到打印机的旧任务需要单独处理。")
                .foregroundStyle(.secondary)
        case .range:
            Text("要补打的输出页").font(.headline)
            TextField("例如 3,1,5-8", text: $plan.range).textFieldStyle(.roundedBorder)
            Text("按填写顺序输出，重复页只取一次。").foregroundStyle(.secondary)
        case .duplex:
            Picker("打印面", selection: $plan.backs) {
                Text("① 正面").tag(false)
                Text("② 背面").tag(true)
            }.pickerStyle(.segmented).labelsHidden()
            Text("共 \((count + 1) / 2) 张纸。两次请使用同一台打印机，系统面板都选单面、1 份、每张 1 页。")
            if plan.backs {
                Toggle("倒序送入背面", isOn: $plan.reverseBacks)
                Toggle("背面旋转 180°", isOn: $plan.rotateBacks)
                if !count.isMultiple(of: 2) {
                    Text("最后一张纸有空白背面，请关闭驱动的跳过空白页功能。").foregroundStyle(.orange)
                }
                Toggle("已核对正面并放回纸叠", isOn: $backConfirmed)
            } else {
                Text("先用两张纸确认进纸方向和顺序。等正面全部出纸后，再选择背面。").foregroundStyle(.secondary)
            }
        }
    }

    private var sidebar: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("整批输出 · \(count) 页").font(.title3.bold())
            Text("\(input.fileCount) 个文件 · \(input.layout.rawValue)").foregroundStyle(.secondary)
            if input.hiddenCount > 0 {
                Text("包含搜索时隐藏的 \(input.hiddenCount) 个勾选文件").foregroundStyle(.orange)
            }
            Text("以下页码按整批预览计算，已计入份数和排版。").foregroundStyle(.secondary)
            Divider()
            options
            if input.layout == .booklet {
                Text("小册子采用 A4 横向排版，自动双面通常选短边翻转。").foregroundStyle(.secondary)
            }
            Spacer()
            if let notice { Text(notice).foregroundStyle(.secondary) }
            if !summary.isEmpty {
                Text("本次输出顺序").font(.headline)
                Text(summary).monospacedDigit()
            }
        }.padding(18).frame(width: 262, alignment: .leading)
    }

    private var current: PDFDocument? { rendered == plan ? output : nil }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Label("打印工具箱", systemImage: "wrench.and.screwdriver").font(.headline)
                Spacer()
                Picker("模式", selection: $plan.mode) {
                    ForEach(OutputPlan.Mode.allCases, id: \.self) { mode in Text(mode.rawValue).tag(mode) }
                }.labelsHidden().pickerStyle(.segmented).frame(width: 410)
            }.padding()
            Divider()
            HStack(spacing: 0) {
                sidebar
                Divider()
                ZStack {
                    Color(nsColor: .underPageBackgroundColor)
                    if let current {
                        DocumentPreview(document: current)
                    } else if let pageError, rendered == plan {
                        Label(pageError, systemImage: "exclamationmark.triangle").padding()
                    } else {
                        ProgressView("生成预览…")
                    }
                }
            }
            Divider()
            HStack {
                Button("返回队列") { dismiss() }.keyboardShortcut(.cancelAction)
                Spacer()
                if let current { Text("本次 \(current.pageCount) 页").foregroundStyle(.secondary) }
                Button("导出本次 PDF") {
                    guard let current else { return }
                    do { try save(current) } catch { errorText = error.localizedDescription }
                }.disabled(current == nil)
                Button("打印\(plan.label)…") {
                    guard let current else { return }
                    do {
                        if try submit(current, plan.label) {
                            notice = "已提交 \(current.pageCount) 页，请核对实际出纸。"
                            backConfirmed = false
                        }
                    } catch { errorText = error.localizedDescription }
                }
                .buttonStyle(.borderedProminent)
                .disabled(current == nil || (plan.mode == .duplex && plan.backs && !backConfirmed))
            }.padding()
        }
        .frame(width: 868, height: 562)
        .modifier(ProblemAlert(message: $errorText))
        .task(id: plan) {
            let request = plan
            backConfirmed = false
            notice = nil
            output = nil
            pageError = nil
            rendered = nil
            do {
                try await Task.sleep(nanoseconds: 120_000_000)
                try Task.checkCancellation()
                output = try request.document(from: input.document)
            } catch is CancellationError { return }
            catch { pageError = error.localizedDescription }
            rendered = request
        }
    }
}
