import SwiftUI

struct ProjectArtifactEditor: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @Environment(\.dismiss) private var dismiss
    @State var artifact: ProjectArtifact
    var refining = false
    @State private var photoImportRequest: PhotoFolderImportRequest?
    @State private var creatingSet = false

    private var isNew: Bool { !workspace.projectCatalog.artifacts.contains { $0.id == artifact.id } }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(refining ? "Refine a region" : isNew ? "New artefact" : "Edit artefact").font(.title2.bold())
            if refining {
                Text(
                    "Create a separate output using selected photos and a geographic crop. Add overlapping photographs if needed. After saving, choose the region under Filters → Clip output. Compatible checkpoints can be reused; changed camera poses can require rebuilding depth. Existing runs and edited copies remain intact."
                )
                .font(.caption).foregroundStyle(.secondary)
            }
            TextField("Artefact name", text: $artifact.name)
            ScrollView {
                ProjectArtifactInputsEditor(
                    artifact: $artifact, photos: workspace.inspection?.project.images ?? [],
                    addPhotoSet: { creatingSet = true },
                    importPhotoSet: { photoImportRequest = workspace.choosePhotoFolders() },
                    canEdit: workspace.canEdit)
                if !refining {
                    Text("Choose shared polygons under Filters in the sidebar to select cameras or clip this output.")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            if workspace.importingPhotos {
                ProgressView(workspace.photoImportProgress?.summary ?? "Importing photo set…")
            }
            if let error = workspace.errorMessage {
                Text(error).font(.callout).foregroundStyle(.red)
            }
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }
                Button(isNew ? "Add artefact" : "Save") { save() }
                    .buttonStyle(.borderedProminent)
                    .disabled(
                        !workspace.canEdit || artifact.name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            }
        }.padding(24).frame(width: 580, height: 640)
            .modifier(
                PhotoFolderDropTarget(workspace: workspace, request: $photoImportRequest, completion: includeImages)
            )
            .sheet(isPresented: $creatingSet) {
                ProjectPhotoSetEditor(workspace: workspace, completion: includeImages)
            }
            .interactiveDismissDisabled(workspace.busy)
    }

    private func includeImages(_ ids: [String]) {
        guard let selected = artifact.imageIds else { return }
        artifact.imageIds = Array(Set(selected).union(ids)).sorted()
    }

    private func save() {
        var catalog = workspace.projectCatalog
        if let index = catalog.artifacts.firstIndex(where: { $0.id == artifact.id }) {
            catalog.artifacts[index] = artifact
        } else {
            catalog.artifacts.append(artifact)
        }
        workspace.save(catalog: catalog) {
            workspace.selectedArtifactID = artifact.id
            dismiss()
        }
    }
}
