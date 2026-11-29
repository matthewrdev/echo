import SwiftUI

struct ProjectTitleDisplay: ViewModifier {
    let hasProject: Bool

    func body(content: Content) -> some View {
        if #available(macOS 15.0, *) {
            content.toolbar(removing: hasProject ? .title : nil)
        } else if hasProject {
            content.navigationTitle("")
        } else {
            content
        }
    }
}
