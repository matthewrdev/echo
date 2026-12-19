import SwiftUI

struct ProjectPolygonEditor: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @Binding var draft: ProjectCatalog
    @Binding var selectedPolygonID: String?
    var focusRequest = 0
    @State private var cameraOpacity = 1.0

    var body: some View {
        let polygonContext = ProjectPolygonMapContext(
            project: workspace.inspection?.project, catalog: draft, artifactID: workspace.selectedArtifactID)

        VStack(alignment: .leading, spacing: 10) {
            HStack {
                if !draft.geoPolygons.isEmpty {
                    Picker("Polygon", selection: $selectedPolygonID) {
                        ForEach(draft.geoPolygons) { polygon in
                            Text(polygon.name).tag(Optional(polygon.id))
                        }
                    }
                }
                Button("Add polygon", systemImage: "plus") {
                    let polygon = ProjectGeoPolygon(name: "Area \(draft.geoPolygons.count + 1)")
                    draft.geoPolygons.append(polygon)
                    selectedPolygonID = polygon.id
                }
                Menu {
                    Button("Copy map crops") { copyMapPolygons() }
                    if let id = selectedPolygonID {
                        let inUse = draft.artifacts.contains { artifact in
                            (artifact.filters ?? []).contains { $0.polygonIds.contains(id) }
                        }
                        Button(inUse ? "Remove polygon (used by filters)" : "Remove polygon", role: .destructive) {
                            removePolygon(id)
                        }.disabled(inUse)
                    }
                } label: {
                    Label("Polygon actions", systemImage: "ellipsis.circle")
                }.labelStyle(.iconOnly).fixedSize()
            }
            if let index = draft.geoPolygons.firstIndex(where: { $0.id == selectedPolygonID }) {
                ProjectPolygonMapEditor(
                    polygon: $draft.geoPolygons[index], context: polygonContext,
                    identity: "\(workspace.root):\(focusRequest)", cameraOpacity: $cameraOpacity)
            } else {
                HStack {
                    Text("Add a polygon, then click the map to draw its boundary.")
                        .font(.callout).foregroundStyle(.secondary)
                    if !polygonContext.cameras.isEmpty {
                        Spacer()
                        CameraOpacitySlider(opacity: $cameraOpacity)
                    }
                }
                NativePhotoMap(
                    cameras: polygonContext.cameras, identity: workspace.root, satellite: true,
                    selected: .constant(nil), singleSelection: { _ in }, gpsPolygons: polygonContext.areas,
                    focusVertices: ProjectPolygonGeometry().focus(
                        polygon: nil, areas: polygonContext.areas, cameras: polygonContext.cameras),
                    focusIdentity: workspace.root + ":polygon-overview", cameraOpacity: cameraOpacity)
            }
        }
    }

    private func copyMapPolygons() {
        for polygon in workspace.inspection?.project.settings.gpsPolygons ?? []
        where polygon.mode == .include && ProjectPolygonGeometry().isValid(polygon.vertices) {
            if !draft.geoPolygons.contains(where: { $0.id == polygon.id }) {
                draft.geoPolygons.append(
                    ProjectGeoPolygon(
                        id: polygon.id, name: "Map area \(draft.geoPolygons.count + 1)", vertices: polygon.vertices))
                selectedPolygonID = polygon.id
            }
        }
    }

    private func removePolygon(_ id: String) {
        draft.geoPolygons.removeAll { $0.id == id }
        selectedPolygonID = draft.geoPolygons.first?.id
        for index in draft.artifacts.indices {
            draft.artifacts[index].geoPolygonIds?.removeAll { $0 == id }
        }
    }
}
