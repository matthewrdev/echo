import SwiftUI

struct RegionExclusionButton: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let photos: [Photo]

    var body: some View {
        let ids = Set(photos.map(\.id)).intersection(workspace.regionPreview?.included ?? [])
        let count = ids.count == 1 ? "1 photo" : "\(ids.count) photos"
        Button(ids.isEmpty ? "Exclude from artefact" : "Exclude \(count) from artefact") {
            exclude(ids, count: count)
        }
        .disabled(ids.isEmpty || !workspace.canEdit)
    }

    private func exclude(_ ids: Set<String>, count: String) {
        let identity = workspace.regionIdentity
        var catalog = workspace.projectCatalog
        guard let project = workspace.inspection?.project,
            let index = catalog.artifacts.firstIndex(where: { $0.id == workspace.selectedArtifactID })
        else { return }

        let artifact = catalog.artifacts[index]
        var message = "The photos will stay in the project and remain available to other artefacts."
        if artifact.imageIds == nil {
            message += " This artefact will use a fixed image list. New imports won’t be added automatically."
        }
        catalog.artifacts[index].excludeImages(ids, projectIDs: project.images.map(\.id))
        workspace.pendingChange = ProjectEditRequest(
            title: "Exclude \(count) from \(artifact.name)?", message: message,
            apply: { [weak workspace] in
                guard let workspace, workspace.canEdit, workspace.regionIdentity == identity else { return }
                workspace.save(catalog: catalog) { workspace.selectedPhotoID = nil }
            }, actionTitle: "Exclude")
    }
}
