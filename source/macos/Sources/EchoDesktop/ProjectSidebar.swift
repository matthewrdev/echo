import SwiftUI

struct ProjectSidebar: View {
    @ObservedObject var workspace: WorkspaceViewModel

    @State private var search = ""

    private var query: String { search.trimmingCharacters(in: .whitespacesAndNewlines) }

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 16) {
                Button("Project settings", systemImage: "gearshape") { workspace.showProcessingSettings() }
                    .help("Project settings")
                Button("Georeference", systemImage: "globe") { workspace.sheet = .georeference }
                    .help("Georeference")
                Button("Placement hints", systemImage: "pin") { workspace.sheet = .hints }
                    .help("Placement hints")
                Button("Generated files", systemImage: "externaldrive") { workspace.sheet = .storage }
                    .help("Generated files")
                Button("Performance", systemImage: "chart.bar.xaxis") { workspace.sheet = .performance }
                    .help("Recorded step timings, timeline and run comparisons")
                Button("Saved runs", systemImage: "clock.arrow.circlepath") { workspace.sheet = .history }
                    .help("Saved runs")
            }
            .labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain).disabled(workspace.inspection == nil)
            .padding(14)
            Divider()
            Text("WORKSPACE").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                .padding(.horizontal, 14).padding(.top, 12).padding(.bottom, 4)
            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Search workspace", text: $search)
                    .textFieldStyle(.plain)
                    .accessibilityIdentifier("workspace.search")
                    .onExitCommand { search = "" }
                if !search.isEmpty {
                    Button("Clear search", systemImage: "xmark.circle.fill") { search = "" }
                        .labelStyle(.iconOnly).buttonStyle(.plain).foregroundStyle(.secondary)
                }
            }
            .padding(7).background(.quaternary, in: RoundedRectangle(cornerRadius: 7))
            .padding(.horizontal, 12).padding(.vertical, 4)
            ZStack {
                ArtifactTreeView(workspace: workspace)
                    .id(workspace.root)
                    .opacity(query.isEmpty ? 1 : 0)
                    .allowsHitTesting(query.isEmpty)
                    .accessibilityHidden(!query.isEmpty)
                if !query.isEmpty {
                    WorkspaceSearchView(workspace: workspace, query: query)
                }
            }
            .onChange(of: workspace.root) { search = "" }
            Divider()
            VStack(alignment: .leading, spacing: 8) {
                Text("ADDITIONAL PROCESSING").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                Button("Stitch terrain…", systemImage: "mountain.2") { workspace.sheet = .terrain }
                    .disabled(!workspace.canStitchTerrain)
                    .help("Combine a saved, geographically aligned textured mesh with elevation and imagery.")
                if !workspace.canStitchTerrain {
                    Text("Available after processing a textured mesh.").font(.caption).foregroundStyle(.secondary)
                }
            }.padding(14)
            Divider()
            Button {
                workspace.sheet = .history
            } label: {
                Label(workspace.viewingDescription, systemImage: "clock.arrow.circlepath")
                    .font(.caption).foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain).padding(14).help("Choose a saved run")
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(.bar)
    }
}
