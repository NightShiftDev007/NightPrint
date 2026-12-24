import AppKit

extension Check {
    @MainActor static func exerciseInstaller(_ dir: URL) throws {
        var meter = OfficeInstaller.Meter(now: 0)
        try check(try meter.sample(512, now: 0.1) && meter.bytes == 512, "progress from the first small chunk")
        try check(try meter.sample(512, now: 14) && meter.speed > 0, "slow download stays on source")
        do {
            _ = try meter.sample(0, now: 29)
            throw PrintIssue("stalled download did not time out")
        } catch let error as URLError where error.code == .timedOut {
            print("PASS 15s stalled download timeout")
        }
        var attempted: [OfficeInstaller.Mirror] = []
        var finished = false
        Task { @MainActor in
            defer { finished = true }
            do {
                _ = try await OfficeInstaller.fetch(preferred: .nju, update: { _ in }) { mirror, _, _ in
                    attempted.append(mirror)
                    if attempted.count == 2 { throw CancellationError() }
                    throw URLError(.timedOut)
                }
            } catch {}
        }
        pump(0.4)
        try check(finished && attempted == [.nju, .tsinghua], "timeout falls back, cancellation prevents more retries")
        // Installation is isolated under the CI test directory, even on images with LibreOffice preinstalled.
        Office.isolatedApplications = dir.appendingPathComponent("Applications")
        let file = try workbook(dir, name: "test-install")
        try reject("invalid DMG rejected") { try OfficeInstaller.verify(file) }
        let taskURL = dir.appendingPathComponent("task.json")
        let entry = TaskFile.Item(path: file.path, range: "", copies: 1, included: true, rotation: nil, sheets: ["首页"])
        let task = TaskFile(version: 1, layout: LayoutMode.original.rawValue, items: [entry])
        try JSONEncoder().encode(task).write(to: taskURL)

        let setup = OfficeSetup.shared
        var replies = [Bool]()
        for _ in 0..<2 { Task { @MainActor in replies.append(await setup.ensure()) } }
        pump(0.4)
        guard let panel = setup.panel else { throw PrintIssue("install prompt missing") }
        try click("office-cancel", window: panel)
        try check(replies == [false, false] && !Office.available && setup.panel == nil, "one prompt, skip without downloading")
        var imported: [QueueFile]?
        var errorMessage: String?
        Task { @MainActor in
            do { imported = try await TaskFile.open(taskURL).0 }
            catch { errorMessage = error.localizedDescription }
        }
        pump(0.4)
        guard let install = setup.panel else { throw PrintIssue("task did not request installation") }
        try click("office-install", window: install)
        let end = Date().addingTimeInterval(720)
        var last: OfficeInstaller.Step?
        var progressed = false
        while imported == nil && errorMessage == nil && setup.failure == nil && Date() < end {
            pump(0.2)
            if let phase = setup.step, phase != last {
                if case let .download(_, _, bytes, _, _) = phase, bytes > 0 && bytes < OfficeInstaller.expectedBytes { progressed = true }
                print("INSTALL \(phase.label)")
                fflush(stdout)
                last = phase
            }
        }
        if let error = setup.failure ?? errorMessage { throw PrintIssue("INSTALL failed: \(error)") }
        try check(progressed, "real download reports bytes before completion")
        try check(Office.available && setup.panel == nil, "verified LibreOffice installation")
        try check(imported?.first?.source.page(at: 0)?.string?.contains("FIRST") == true, "resume workbook import after installation")
        var alreadyInstalled = false
        Task { @MainActor in alreadyInstalled = await setup.ensure() }
        pump(0.3)
        try check(alreadyInstalled && setup.panel == nil, "existing installation reused")
    }
}
