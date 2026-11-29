import SwiftUI

struct ProjectTitleView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var renaming: RecentProject?

    var body: some View {
        ProjectTitleLabel(
            title: workspace.inspection?.project.name ?? "Projects",
            canRename: workspace.canEdit && !workspace.openingProject
        ) {
            if let project = workspace.inspection?.project {
                renaming = RecentProject(path: workspace.root, name: project.name, lastOpened: Date())
            }
        }
        .fixedSize()
        .accessibilityLabel(workspace.inspection?.project.name ?? "Projects")
        .help("Right-click to rename project")
        .sheet(item: $renaming) { project in
            RenameProjectView(project: project, workspace: workspace)
        }
    }
}
