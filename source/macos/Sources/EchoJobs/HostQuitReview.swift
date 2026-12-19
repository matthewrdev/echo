import AppKit

@MainActor
public struct HostQuitReview {
    private let client: HostCommandClient
    private let name: String

    public init(client: HostCommandClient, name: String) {
        self.client = client
        self.name = name
    }

    public func confirm() -> Bool {
        let alert = NSAlert()
        do {
            let data = try client.executeSynchronously(["jobs", "list"])
            let jobs = try JSONDecoder().decode([EchoHostJob].self, from: data)
            let active = jobs.filter { !$0.isFinished }
            guard let first = active.first else { return true }
            alert.messageText = "Quit \(name) with unfinished jobs?"
            let summary =
                active.count == 1
                ? "\(first.projectURL.deletingPathExtension().lastPathComponent) is \(first.state)."
                : "Echo Host has \(active.count) unfinished jobs."
            alert.informativeText =
                "\(summary) Quitting \(name) leaves the host running. Restarting your Mac or logging out interrupts processing. You can resume from saved checkpoints."
        } catch {
            alert.messageText = "Quit \(name) without checking jobs?"
            alert.informativeText =
                "Echo could not check for active jobs. Restarting your Mac could interrupt processing."
        }
        alert.alertStyle = .warning
        alert.addButton(withTitle: "Keep Open").keyEquivalent = "\r"
        alert.addButton(withTitle: "Quit \(name)").keyEquivalent = ""
        NSApp.activate()
        return alert.runModal() == .alertSecondButtonReturn
    }
}
