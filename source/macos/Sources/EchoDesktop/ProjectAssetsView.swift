import SwiftUI

struct ProjectAssetsView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var polygonsExpanded = true
    @State private var editing = false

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
                        Button(polygon.name, systemImage: "point.3.connected.trianglepath.dotted") { editing = true }
                            .buttonStyle(.plain)
                    }
                    Button(
                        workspace.projectCatalog.geoPolygons.isEmpty ? "Add geographic polygon…" : "Manage polygons…"
                    ) {
                        editing = true
                    }
                    .buttonStyle(.plain).foregroundStyle(.secondary)
                }
                .font(.caption).padding(.leading, 24).padding(.bottom, 6)
                .disabled(workspace.inspection == nil || !workspace.canEdit)
            } label: {
                Label("Geographic polygons", systemImage: "map")
                    .font(.subheadline.weight(.semibold))
            }
        }
        .sheet(isPresented: $editing) {
            ProjectCatalogEditor(workspace: workspace, initialTab: "polygons")
        }
    }
}
