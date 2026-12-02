import SwiftUI

struct ArtifactTreeView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var assetsExpanded = true

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 8) {
                DisclosureGroup(isExpanded: $assetsExpanded) {
                    ProjectAssetsView(workspace: workspace)
                        .padding(.leading, 12)
                } label: {
                    Label("Assets", systemImage: "folder")
                        .font(.subheadline.weight(.semibold))
                }
                ProjectArtifactsView(workspace: workspace)
            }
            .disclosureGroupStyle(ClickableDisclosureStyle())
            .padding(8)
        }
        .accessibilityLabel("Workspace assets and artefacts")
        .onChange(of: workspace.destination) { _, destination in
            if destination == .images { assetsExpanded = true }
        }
    }
}
