import EchoMaps
import SwiftUI

struct WorkspaceSearchView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let query: String
    @EnvironmentObject private var maps: MapboxSettings
    @StateObject private var polygons = ProjectPolygonWindow()
    @State private var editingTerrain = false
    @State private var editingFilter: WorkspaceSearchResult?

    var body: some View {
        let results = WorkspaceSearchResult.matches(query, in: workspace.projectCatalog)
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 4) {
                if results.isEmpty {
                    Text("No workspace matches").foregroundStyle(.secondary).padding()
                }
                ForEach(results) { result in
                    Button {
                        open(result)
                    } label: {
                        HStack {
                            Image(systemName: result.symbol).frame(width: 20).foregroundStyle(.secondary)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(result.title).font(.subheadline.weight(.semibold))
                                Text(result.path).font(.caption).foregroundStyle(.secondary)
                            }
                            Spacer(minLength: 0)
                            if case .destination(let id, .overview) = result.target,
                                workspace.workingRun?.artifactID == id
                            {
                                ProgressView().controlSize(.small).accessibilityLabel("Processing \(result.title)")
                            }
                        }
                        .padding(6).frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle())
                    }
                    .buttonStyle(.plain).disabled(!available(result.target))
                }
            }.padding(8)
        }
        .id(query)
        .sheet(item: $editingFilter) { result in
            if case .filter(let id, let filter) = result.target {
                ArtifactFilterEditor(workspace: workspace, artifactID: id, filter: filter)
            }
        }
        .sheet(isPresented: $editingTerrain) {
            ProjectCatalogEditor(workspace: workspace, initialTab: "terrain")
        }
        .onDisappear { polygons.close() }
    }

    private func available(_ target: WorkspaceSearchTarget) -> Bool {
        switch target {
        case .filter, .polygon, .terrain: return workspace.canEdit
        case .sheet(.terrain): return workspace.canStitchTerrain
        default: return workspace.inspection != nil
        }
    }

    private func open(_ result: WorkspaceSearchResult) {
        switch result.target {
        case .images: workspace.destination = .images
        case .destination(let id, let destination):
            workspace.selectedArtifactID = id
            workspace.destination = destination
        case .filter: editingFilter = result
        case .polygon(let id): polygons.open(workspace: workspace, maps: maps, polygonID: id)
        case .terrain: editingTerrain = true
        case .dem(let id):
            workspace.destination = .overview
            workspace.regionDEM = id
        case .sheet(.settings): workspace.showProcessingSettings()
        case .sheet(let sheet): workspace.sheet = sheet
        }
    }
}
