import SwiftUI

struct ArtifactFiltersTree: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let artifact: ProjectArtifact
    @State private var expanded = false
    @State private var editing: ProjectArtifactFilter?

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            HStack(spacing: 0) {
                Button {
                    expanded.toggle()
                } label: {
                    HStack(spacing: 0) {
                        Image(systemName: expanded ? "chevron.down" : "chevron.right")
                            .font(.system(size: 9, weight: .semibold)).foregroundStyle(.secondary)
                            .frame(width: 24, height: 32)
                        Label("Filters", systemImage: "line.3.horizontal.decrease.circle")
                            .labelStyle(WorkspaceTreeLabelStyle()).font(.subheadline.weight(.semibold))
                    }.contentShape(Rectangle())
                }.buttonStyle(.plain)
                Spacer(minLength: 0)
                Menu {
                    Button("Geographic polygons…") { add("geographic") }
                    Button("Exclude from area…") { add("excludeArea") }
                    Button("DEM visibility…") { add("dem") }
                    Button("Image sets…") { add("imageSet") }
                } label: {
                    Image(systemName: "plus").frame(width: 24, height: 24)
                }
                .menuStyle(.borderlessButton).fixedSize().help("Add filter")
                .accessibilityLabel("Add filter to \(artifact.name)")
                .disabled(!workspace.canEdit || workspace.inspection == nil)
            }
            if expanded {
                VStack(alignment: .leading, spacing: 6) {
                    if artifact.imageIds != nil {
                        Text("Image selection · \(artifact.imageIds?.count ?? 0)").foregroundStyle(.secondary)
                    }
                    if let ids = artifact.geoPolygonIds ?? artifact.geoPolygonId.map({ [$0] }), !ids.isEmpty {
                        Button(
                            ids.count == 1 ? "Output boundary · 1 polygon" : "Output boundary · \(ids.count) polygons"
                        ) {
                            workspace.selectedArtifactID = artifact.id
                            workspace.destination = .overview
                        }.buttonStyle(.plain).foregroundStyle(.secondary)
                    }
                    ForEach(artifact.filters ?? []) { filter in
                        Button {
                            editing = filter
                        } label: {
                            Label(filter.title + (filter.enabled ? "" : " (off)"), systemImage: filter.symbol)
                                .labelStyle(WorkspaceTreeLabelStyle()).lineLimit(1)
                        }
                        .buttonStyle(.plain).disabled(!workspace.canEdit)
                        .help(details(filter))
                    }
                    if (artifact.filters ?? []).isEmpty {
                        Text("Add a filter to narrow input images.").foregroundStyle(.secondary)
                    }
                }.font(.caption).padding(.leading, 24).padding(.bottom, 6)
            }
        }
        .sheet(item: $editing) { filter in
            ArtifactFilterEditor(workspace: workspace, artifactID: artifact.id, filter: filter)
        }
        .accessibilityIdentifier("project.artifact.\(artifact.id).filters")
    }

    private func add(_ kind: String) {
        expanded = true
        var filter = ProjectArtifactFilter(kind: kind)
        if kind == "excludeArea" { filter.polygonMode = "cameraLocation" }
        editing = filter
    }

    private func details(_ filter: ProjectArtifactFilter) -> String {
        if filter.kind == "imageSet" { return filter.imageSets.joined(separator: ", ") }
        if filter.kind == "excludeArea" {
            let scope = filter.imageSets.isEmpty ? "All images" : filter.imageSets.joined(separator: ", ")
            return [filter.boundary?.name, scope].compactMap { $0 }.joined(separator: " · ")
        }
        return workspace.projectCatalog.geoPolygons.filter { filter.polygonIds.contains($0.id) }
            .map(\.name).joined(separator: ", ")
    }
}
