import SwiftUI

struct ProjectPolygonWindowContent: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @ObservedObject var editor: ProjectPolygonWindow
    let projectID: String
    let revision: Int

    private var stale: Bool {
        workspace.inspection?.project.id != projectID || workspace.inspection?.project.revision != revision
    }

    var body: some View {
        VStack(spacing: 12) {
            ProjectPolygonEditor(
                workspace: workspace, draft: $editor.draft, selectedPolygonID: $editor.selectedPolygonID,
                focusRequest: editor.focusRequest)
            HStack {
                if stale {
                    Text("Project changed. Reopen the polygon window before editing.").foregroundStyle(.secondary)
                } else if let error = workspace.errorMessage {
                    Text(error).foregroundStyle(.red)
                }
                Spacer()
                Button("Cancel") { editor.close() }.keyboardShortcut(.cancelAction)
                Button("Save") {
                    workspace.save(catalog: editor.draft) { editor.close() }
                }.keyboardShortcut(.defaultAction)
                    .disabled(
                        stale || !workspace.canEdit
                            || editor.draft.geoPolygons.contains {
                                !ProjectPolygonGeometry().isValid($0.vertices)
                            })
            }
        }.padding(16)
    }
}
