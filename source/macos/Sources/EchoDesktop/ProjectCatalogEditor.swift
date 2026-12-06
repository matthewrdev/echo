import SwiftUI

struct ProjectCatalogEditor: View {
    @ObservedObject var workspace: WorkspaceViewModel
    var initialTab = "artifacts"
    @State private var selectedTab = "artifacts"
    @Environment(\.dismiss) private var dismiss
    @State private var draft = ProjectCatalog()
    @State private var selectedPolygonID: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("Project artefacts and layers").font(.title2.bold())
            Text(
                "Each artefact can include selected images and geographic polygons, and define its own processing settings. Unspecified selections include all."
            )
            .foregroundStyle(.secondary)
            TabView(selection: $selectedTab) {
                artifacts.tabItem { Text("Artefacts") }.tag("artifacts")
                polygons.tabItem { Text("Geographic polygons") }.tag("polygons")
                terrain.tabItem { Text("Terrain layers") }.tag("terrain")
            }
            if let error = workspace.errorMessage {
                Text(error).font(.callout).foregroundStyle(.red)
            }
            HStack {
                Text("Select an artefact in the sidebar to edit its processing settings.")
                    .font(.caption).foregroundStyle(.secondary)
                Spacer()
                Button("Cancel") { dismiss() }
                Button("Save") {
                    workspace.save(catalog: draft) { dismiss() }
                }.buttonStyle(.borderedProminent)
                    .disabled(
                        !workspace.canEdit
                            || draft.geoPolygons.contains { !ProjectPolygonGeometry().isValid($0.vertices) })
            }
        }
        .padding(24).frame(width: 760, height: 620)
        .onAppear {
            draft = workspace.projectCatalog
            selectedTab = initialTab
            selectedPolygonID = draft.geoPolygons.first?.id
        }
    }

    private var artifacts: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                ForEach($draft.artifacts) { $artifact in
                    GroupBox {
                        VStack(alignment: .leading, spacing: 8) {
                            TextField("Name", text: $artifact.name)
                            Text("ID: \(artifact.id)").font(.caption).foregroundStyle(.secondary).textSelection(
                                .enabled)
                            ProjectArtifactInputsEditor(
                                artifact: $artifact, photos: workspace.inspection?.project.images ?? [],
                                polygons: draft.geoPolygons)
                            TextField("Description", text: metadataDescription($artifact.metadata))
                            HStack {
                                Text(
                                    artifact.settings == nil
                                        ? "Uses project settings" : "Has its own processing settings"
                                )
                                .font(.caption).foregroundStyle(.secondary)
                                Spacer()
                                if artifact.settings != nil {
                                    Button("Use project settings") { artifact.settings = nil }
                                }
                                if artifact.id != "default" {
                                    Button("Remove") { draft.artifacts.removeAll { $0.id == artifact.id } }
                                }
                            }
                        }.padding(8)
                    }
                }
                Button("Add artefact", systemImage: "plus") {
                    draft.artifacts.append(ProjectArtifact())
                }
            }.padding(12)
        }
    }

    private var polygonContext: ProjectPolygonMapContext {
        ProjectPolygonMapContext(
            project: workspace.inspection?.project, catalog: draft, artifactID: workspace.selectedArtifactID)
    }

    private var polygons: some View {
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
                Button("Copy map crops") { copyMapPolygons() }
            }
            if let index = draft.geoPolygons.firstIndex(where: { $0.id == selectedPolygonID }) {
                ProjectPolygonMapEditor(
                    polygon: $draft.geoPolygons[index], context: polygonContext, identity: workspace.root)
                HStack {
                    Spacer()
                    Button("Remove polygon") { removePolygon(draft.geoPolygons[index].id) }
                        .disabled(
                            draft.artifacts.contains { artifact in
                                (artifact.filters ?? []).contains {
                                    $0.polygonIds.contains(draft.geoPolygons[index].id)
                                }
                            }
                        )
                        .help("Remove filters referencing this polygon before deleting it.")
                }
            } else {
                Text("Add a polygon, then click the map to draw its boundary.")
                    .font(.callout).foregroundStyle(.secondary)
                NativePhotoMap(
                    cameras: polygonContext.cameras, identity: workspace.root, satellite: true,
                    selected: .constant(nil), singleSelection: { _ in }, gpsPolygons: polygonContext.areas,
                    focusVertices: ProjectPolygonGeometry().focus(
                        polygon: nil, areas: polygonContext.areas, cameras: polygonContext.cameras),
                    focusIdentity: workspace.root + ":polygon-overview")
            }
        }.padding(12)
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

    private var terrain: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                Text("Save elevation and imagery sources here for terrain stitching.")
                    .font(.callout).foregroundStyle(.secondary)
                ForEach($draft.terrainLayers) { $layer in
                    GroupBox {
                        VStack(alignment: .leading, spacing: 8) {
                            TextField("Name", text: $layer.name)
                            TextField("Elevation source path or URL", text: $layer.elevationSource)
                            TextField(
                                "Imagery source path or URL",
                                text: Binding(
                                    get: { layer.imagerySource ?? "" },
                                    set: { layer.imagerySource = $0.isEmpty ? nil : $0 }))
                            TextField("Description", text: metadataDescription($layer.metadata))
                            Button("Remove layer") { draft.terrainLayers.removeAll { $0.id == layer.id } }
                        }.padding(8)
                    }
                }
                Button("Add terrain layer", systemImage: "plus") { draft.terrainLayers.append(ProjectTerrainLayer()) }
            }.padding(12)
        }
    }

    private func metadataDescription(_ metadata: Binding<[String: String]>) -> Binding<String> {
        Binding(get: { metadata.wrappedValue["description"] ?? "" }, set: { metadata.wrappedValue["description"] = $0 })
    }

    private func removePolygon(_ id: String) {
        draft.geoPolygons.removeAll { $0.id == id }
        selectedPolygonID = draft.geoPolygons.first?.id
        for index in draft.artifacts.indices {
            if draft.artifacts[index].geoPolygonId == id {
                draft.artifacts[index].geoPolygonId = nil
                draft.artifacts[index].geoPolygonIds = []
            }
            draft.artifacts[index].geoPolygonIds?.removeAll { $0 == id }
        }
    }
}
