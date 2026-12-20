import AppKit

@MainActor
final class EchoApplicationDelegate: NSObject, NSApplicationDelegate {
    var termination: ApplicationTerminationCoordinator?
    var isImportingDrone: (() -> Bool)?
    var openModel: ((URL) -> Void)?
    var openProject: ((URL) -> Void)?
    var showProjects: (() -> Void)?
    var launchModel: URL?

    func applicationWillFinishLaunching(_ notification: Notification) {
        // Direct executable launches must also receive normal keyboard focus.
        NSApplication.shared.setActivationPolicy(.regular)
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApplication.shared.activate()
        let monitor = Bundle.main.bundleURL.appendingPathComponent("Contents/Helpers/EchoMonitor.app")
        if FileManager.default.fileExists(atPath: monitor.path) {
            let configuration = NSWorkspace.OpenConfiguration()
            configuration.activates = false
            NSWorkspace.shared.openApplication(at: monitor, configuration: configuration) { _, error in
                if let error { NSLog("Echo monitor launch failed: %@", error.localizedDescription) }
            }
        }
        if let launchModel { openModel?(launchModel) }
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        for url in urls {
            guard url.isFileURL else { continue }
            if url.pathExtension.lowercased() == "echo" {
                openProject?(url)
                showProjects?()
            } else if ["glb", "splat"].contains(url.pathExtension.lowercased()) {
                openModel?(url)
            }
        }
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        if isImportingDrone?() == true {
            let alert = NSAlert()
            alert.messageText = "Drone Import is working"
            alert.informativeText = "Wait for the current operation to finish before quitting Echo."
            alert.runModal()
            restoreWindowIfNeeded(sender)
            return .terminateCancel
        }
        let reply =
            termination?.requestTermination { [weak self] allowed in
                if !allowed { self?.restoreWindowIfNeeded(sender) }
                sender.reply(toApplicationShouldTerminate: allowed)
            } ?? .terminateNow
        if reply == .terminateCancel { restoreWindowIfNeeded(sender) }
        return reply
    }

    private func restoreWindowIfNeeded(_ application: NSApplication) {
        // Closing the quit alert can trigger another last-window quit if no workspace remains.
        guard !application.windows.contains(where: { $0.canBecomeMain && ($0.isVisible || $0.isMiniaturized) }) else {
            return
        }
        showProjects?()
    }
}
