import AppKit

@MainActor
final class EchoApplicationDelegate: NSObject, NSApplicationDelegate {
    var termination: ApplicationTerminationCoordinator?
    var isImportingDrone: (() -> Bool)?

    func applicationWillFinishLaunching(_ notification: Notification) {
        // Direct executable launches must also receive normal keyboard focus.
        NSApplication.shared.setActivationPolicy(.regular)
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApplication.shared.activate()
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
