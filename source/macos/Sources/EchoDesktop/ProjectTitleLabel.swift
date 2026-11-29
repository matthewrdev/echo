import SwiftUI

struct ProjectTitleLabel: NSViewRepresentable {
    let title: String
    let canRename: Bool
    let rename: () -> Void

    func makeNSView(context: Context) -> ProjectTitleButton {
        ProjectTitleButton()
    }

    func updateNSView(_ button: ProjectTitleButton, context: Context) {
        button.title = title
        button.canRename = canRename
        button.rename = rename
        button.setAccessibilityLabel(title)
        button.setAccessibilityHelp("Right-click to rename project")
        button.invalidateIntrinsicContentSize()
    }
}
