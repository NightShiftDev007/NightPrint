import AppKit

extension Check {
    @MainActor static func exerciseInstaller(_ dir: URL) throws {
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
        while imported == nil && errorMessage == nil && setup.failure == nil && Date() < end {
            pump(0.2)
            if let phase = setup.step, phase != last {
                print("INSTALL \(phase.label)")
                fflush(stdout)
                last = phase
            }
        }
        if let error = setup.failure ?? errorMessage { throw PrintIssue("INSTALL failed: \(error)") }
        try check(Office.available && setup.panel == nil, "verified LibreOffice installation")
        try check(imported?.first?.source.page(at: 0)?.string?.contains("FIRST") == true, "resume workbook import after installation")
        var alreadyInstalled = false
        Task { @MainActor in alreadyInstalled = await setup.ensure() }
        pump(0.3)
        try check(alreadyInstalled && setup.panel == nil, "existing installation reused")
    }
}
