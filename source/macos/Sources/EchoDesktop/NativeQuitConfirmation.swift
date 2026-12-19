import AppKit

@MainActor
final class NativeQuitConfirmation: QuitConfirmation {
    private let backgroundProcessing: Bool

    init(backgroundProcessing: Bool = false) {
        self.backgroundProcessing = backgroundProcessing
    }

    func makeAlert() -> NSAlert {
        let alert = NSAlert()
        alert.alertStyle = .warning
        if backgroundProcessing {
            alert.messageText = "Finish local work and quit Echo?"
            alert.informativeText =
                "Echo will wait for local operations and submissions to finish. Echo Host will continue processing submitted jobs. Restarting your Mac or logging out interrupts processing."
            alert.addButton(withTitle: "Keep Open").keyEquivalent = "\r"
            alert.addButton(withTitle: "Finish and Quit").keyEquivalent = ""
            return alert
        }
        alert.messageText = "Processing is still running"
        alert.informativeText =
            "Stop processing and quit Echo? Completed checkpoints will be kept so you can resume later. The current unfinished image or stage may need to run again. Echo will wait for processing to stop, or for an import or save to finish, before closing."
        alert.addButton(withTitle: "Keep Processing").keyEquivalent = "\r"
        alert.addButton(withTitle: "Stop and Quit").keyEquivalent = ""
        return alert
    }

    func confirmStopAndQuit() -> Bool {
        makeAlert().runModal() == .alertSecondButtonReturn
    }

    func showFailure(_ error: Error) {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = "Echo could not stop processing safely"
        alert.informativeText = "Echo will stay open. \(error.localizedDescription)"
        alert.addButton(withTitle: "OK")
        alert.runModal()
    }
}
