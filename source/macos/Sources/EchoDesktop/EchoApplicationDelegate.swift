import AppKit

@MainActor
final class EchoApplicationDelegate: NSObject, NSApplicationDelegate {
    var termination: ApplicationTerminationCoordinator?
    var isImportingDrone: (() -> Bool)?
    var openModel: ((URL) -> Void)?
    var openProject: ((URL) -> Void)?
    var showProjects: (() -> Void)?
    var launchModel: URL?
    var startDiagnostics: (() -> Void)?

    func applicationWillFinishLaunching(_ notification: Notification) {
        // Direct executable launches must also receive normal keyboard focus.
        NSApplication.shared.setActivationPolicy(.regular)
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApplication.shared.activate()
        startDiagnostics?()
        if let launchModel { openModel?(launchModel) }
    }

    func application(_ application: NSApplication, open urls: [URL]) {
        for url in urls {
            guard url.isFileURL else { continue }
            if url.pathExtension.lowercased() == "echo" {
                openProject?(url)
                showProjects?()
            } else if url.pathExtension.lowercased() == "glb" {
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
            return .terminateCancel
        }
        return termination?.requestTermination { allowed in
            sender.reply(toApplicationShouldTerminate: allowed)
        } ?? .terminateNow
    }
}
