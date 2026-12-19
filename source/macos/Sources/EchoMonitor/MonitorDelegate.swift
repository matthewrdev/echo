import AppKit
import EchoJobs

@MainActor
final class MonitorDelegate: NSObject, NSApplicationDelegate {
    var review: HostQuitReview?
    var didLaunch: (() -> Void)?

    func applicationDidFinishLaunching(_ notification: Notification) {
        didLaunch?()
    }

    private var reviewing = false
    private var approved = false

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        if approved { return .terminateNow }
        guard !reviewing else { return .terminateCancel }
        reviewing = true
        defer { reviewing = false }
        approved = review?.confirm() ?? true
        return approved ? .terminateNow : .terminateCancel
    }
}
