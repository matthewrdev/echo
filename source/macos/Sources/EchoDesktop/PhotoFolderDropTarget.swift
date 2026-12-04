import SwiftUI

struct PhotoFolderDropTarget: ViewModifier {
    @ObservedObject var workspace: WorkspaceViewModel
    @Binding var request: PhotoFolderImportRequest?
    var completion: ([String]) -> Void = { _ in }
    @State private var targeted = false

    func body(content: Content) -> some View {
        content
            .dropDestination(for: URL.self) { directories, _ in
                if workspace.inspection == nil {
                    return workspace.startProjectFromDrop(directories)
                }
                guard workspace.canEdit, let project = workspace.inspection?.project else { return false }
                do {
                    request = try PhotoFolderImportRequest(
                        directories: directories, projectRoot: workspace.root, projectName: project.name)
                    return true
                } catch {
                    workspace.errorMessage = error.localizedDescription
                    return false
                }
            } isTargeted: {
                targeted = $0
            }
            .overlay {
                if targeted && workspace.canEdit && !workspace.openingProject {
                    RoundedRectangle(cornerRadius: 8).stroke(Color.accentColor, lineWidth: 3)
                        .background(Color.accentColor.opacity(0.06))
                        .overlay {
                            Label(
                                workspace.inspection == nil
                                    ? "Drop a photo folder to start a project" : "Drop photo folders to review import",
                                systemImage: "folder.badge.plus"
                            )
                            .padding(16).background(.regularMaterial, in: RoundedRectangle(cornerRadius: 8))
                        }
                        .allowsHitTesting(false)
                }
            }
            .sheet(item: $request) { request in
                PhotoFolderImportConfirmation(workspace: workspace, request: request, completion: completion)
            }
    }
}
