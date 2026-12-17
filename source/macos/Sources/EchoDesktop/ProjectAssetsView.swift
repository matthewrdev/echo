import EchoMaps
import SwiftUI

struct ProjectAssetsView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @EnvironmentObject private var maps: MapboxSettings
    @State private var polygonsExpanded = false
    @StateObject private var polygons = ProjectPolygonWindow()
    @State private var terrainExpanded = true
    @State private var demExpanded = true
    @State private var editingTerrain = false
    @State private var editingDem: ProjectDemSource?

    private var photos: [Photo] { workspace.inspection?.project.images ?? [] }

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            ArtifactTreeNode(
                title: "Images", symbol: "photo.on.rectangle.angled",
                selected: workspace.destination == .images,
                settingsAction: { workspace.showImageSettings() },
                select: { workspace.destination = .images }
            ) {
                VStack(alignment: .leading, spacing: 3) {
                    if workspace.importingPhotos {
                        Text(workspace.photoImportProgress?.summary ?? "Counting photos…")
                            .foregroundStyle(Color.accentColor).monospacedDigit()
                        if let progress = workspace.photoImportProgress {
                            ProgressView(value: progress.fractionCompleted).accessibilityLabel(progress.summary)
                        }
                    } else {
                        Text(
                            "\(photos.count.formatted()) photographs · \(photos.filter(\.enabled).count.formatted()) enabled"
                        )
                        Text("\(photos.filter { $0.gps != nil }.count.formatted()) with GPS")
                    }
                }
            }
            DisclosureGroup(isExpanded: $polygonsExpanded) {
                VStack(alignment: .leading, spacing: 6) {
                    ForEach(workspace.projectCatalog.geoPolygons) { polygon in
                        Button(polygon.name, systemImage: "point.3.connected.trianglepath.dotted") {
                            polygons.open(workspace: workspace, maps: maps, polygonID: polygon.id)
                        }
                        .buttonStyle(.plain)
                    }
                    Button(
                        workspace.projectCatalog.geoPolygons.isEmpty ? "Add geographic polygon…" : "Manage polygons…"
                    ) {
                        polygons.open(workspace: workspace, maps: maps)
                    }
                    .buttonStyle(.plain).foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .font(.caption).padding(.leading, 24).padding(.bottom, 6)
                .disabled(workspace.inspection == nil || !workspace.canEdit)
            } label: {
                Label("Geographic polygons", systemImage: "map")
                    .font(.subheadline.weight(.semibold))
            }
            DisclosureGroup(isExpanded: $terrainExpanded) {
                VStack(alignment: .leading, spacing: 6) {
                    ForEach(workspace.projectCatalog.terrainLayers) { layer in
                        Button(layer.name, systemImage: "mountain.2") { editingTerrain = true }.buttonStyle(.plain)
                    }
                    Button("Add / manage terrain…", systemImage: "plus") { editingTerrain = true }
                        .buttonStyle(.plain).foregroundStyle(.secondary)
                }.frame(maxWidth: .infinity, alignment: .leading)
                    .font(.caption).padding(.leading, 24).padding(.bottom, 6)
                    .disabled(workspace.inspection == nil || !workspace.canEdit)
            } label: {
                Label("Terrain", systemImage: "mountain.2").font(.subheadline.weight(.semibold))
            }
            DisclosureGroup(isExpanded: $demExpanded) {
                VStack(alignment: .leading, spacing: 6) {
                    ForEach(workspace.projectCatalog.demSources ?? []) { source in
                        HStack {
                            Button(source.name, systemImage: "square.3.layers.3d") {
                                workspace.destination = .overview
                                workspace.regionDEM = source.id
                            }.help("View over the selected artefact")
                            Spacer()
                            Button("Edit source", systemImage: "slider.horizontal.3") { editingDem = source }
                                .labelStyle(.iconOnly).help("Edit DEM source")
                        }.buttonStyle(.plain).contextMenu {
                            Button("Edit DEM source…") { editingDem = source }
                        }
                    }
                    Button("Add DEM source…", systemImage: "plus") { editingDem = ProjectDemSource() }
                        .buttonStyle(.plain).foregroundStyle(.secondary)
                }.frame(maxWidth: .infinity, alignment: .leading)
                    .font(.caption).padding(.leading, 24).padding(.bottom, 6)
                    .disabled(workspace.inspection == nil || !workspace.canEdit)
            } label: {
                Label("DEM", systemImage: "square.3.layers.3d").font(.subheadline.weight(.semibold))
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .disclosureGroupStyle(ClickableDisclosureStyle())
        .labelStyle(WorkspaceTreeLabelStyle())
        .sheet(isPresented: $editingTerrain) {
            ProjectCatalogEditor(workspace: workspace, initialTab: "terrain")
        }
        .sheet(item: $editingDem) { source in
            ProjectDemSourceEditor(workspace: workspace, source: source)
        }
        .onChange(of: workspace.root) { polygons.close() }
    }
}
