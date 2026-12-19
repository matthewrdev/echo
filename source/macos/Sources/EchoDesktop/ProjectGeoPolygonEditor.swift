import SwiftUI

struct ProjectGeoPolygonEditor: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let completion: (String) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var polygon = ProjectGeoPolygon()
    @State private var cameraOpacity = 1.0

    private var context: ProjectPolygonMapContext {
        ProjectPolygonMapContext(
            project: workspace.inspection?.project, catalog: workspace.projectCatalog,
            artifactID: workspace.selectedArtifactID)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("New geographic polygon").font(.title2.bold())
            ProjectPolygonMapEditor(
                polygon: $polygon, context: context, identity: workspace.root, cameraOpacity: $cameraOpacity)
            Text("The polygon is saved to shared project assets and included in this artefact.")
                .font(.caption).foregroundStyle(.secondary)
            if let error = workspace.errorMessage { Text(error).foregroundStyle(.red).font(.callout) }
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }
                Button("Add polygon") {
                    var catalog = workspace.projectCatalog
                    catalog.geoPolygons.append(polygon)
                    workspace.save(catalog: catalog) {
                        completion(polygon.id)
                        dismiss()
                    }
                }
                .buttonStyle(.borderedProminent).disabled(
                    !workspace.canEdit || !ProjectPolygonGeometry().isValid(polygon.vertices))
            }
        }.padding(24).frame(width: 760, height: 620)
    }
}
