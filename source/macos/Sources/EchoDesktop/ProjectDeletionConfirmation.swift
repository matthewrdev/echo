import AppKit

@MainActor
final class ProjectDeletionConfirmation: NSObject, NSTextFieldDelegate {
    private let folder: URL
    private var requiredName = ""
    private weak var deleteButton: NSButton?

    init(folder: URL) {
        self.folder = folder
    }

    func missingProject(_ project: RecentProject) -> NSAlert {
        let alert = makeAlert(action: "Remove from Recents")
        alert.messageText = "Remove “\(project.name)” from recents?"
        alert.informativeText = "Echo can’t find this project. No files will be deleted.\n\n\(project.path)"
        return alert
    }

    func review(_ project: RecentProject) -> NSAlert {
        let alert = makeAlert(action: "Continue…")
        alert.messageText = "Delete “\(project.name)” from disk?"
        alert.informativeText =
            "Echo will permanently delete this entire folder, including imported photos, saved runs, meshes and any other files inside it."
            + "\n\n\(folder.path)\n\nTo keep the files, cancel and choose “Remove from recents”."
        return alert
    }

    func confirm(name: String, present: (NSAlert) -> NSApplication.ModalResponse) -> Bool {
        requiredName = name
        let alert = makeAlert(action: "Delete Permanently")
        alert.alertStyle = .critical
        alert.messageText = "Permanently delete “\(name)”?"
        alert.informativeText =
            "This folder and all its contents will be deleted immediately. This cannot be undone."
            + "\n\n\(folder.path)\n\nType “\(name)” to confirm."
        deleteButton = alert.buttons.last
        deleteButton?.hasDestructiveAction = true
        deleteButton?.isEnabled = false

        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 320, height: 24))
        field.placeholderString = "Project name"
        field.setAccessibilityLabel("Project name")
        field.delegate = self
        alert.accessoryView = field
        alert.window.initialFirstResponder = field

        return present(alert) == .alertSecondButtonReturn && matches(field.stringValue)
    }

    func controlTextDidChange(_ notification: Notification) {
        guard let field = notification.object as? NSTextField else { return }
        deleteButton?.isEnabled = matches(field.stringValue)
    }

    private func matches(_ value: String) -> Bool {
        !requiredName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && value == requiredName
    }

    private func makeAlert(action: String) -> NSAlert {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.addButton(withTitle: "Cancel").keyEquivalent = "\u{1b}"
        alert.addButton(withTitle: action).keyEquivalent = ""
        return alert
    }
}
