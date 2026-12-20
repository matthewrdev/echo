import SwiftUI

struct ProjectArtifactsView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var expanded = true
    @State private var editing = false
    @State private var newArtifact: ProjectArtifact?

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack {
                Button {
                    expanded.toggle()
                } label: {
                    HStack(spacing: 0) {
                        Image(systemName: expanded ? "chevron.down" : "chevron.right")
                            .font(.system(size: 9, weight: .semibold)).foregroundStyle(.secondary)
                            .frame(width: 24, height: 32)
                        Label("Artefacts", systemImage: "shippingbox").labelStyle(WorkspaceTreeLabelStyle())
                            .font(.subheadline.weight(.semibold))
                    }.contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("\(expanded ? "Collapse" : "Expand") Artefacts")
                Spacer()
                Button {
                    expanded = true
                    newArtifact = ProjectArtifact(name: "New artefact", geoPolygonIds: [], usesClipFilters: true)
                } label: {
                    Image(systemName: "plus").frame(width: 24, height: 24).contentShape(Rectangle())
                }
                .buttonStyle(.borderless).help("Add artefact")
                .accessibilityLabel("Add artefact").accessibilityIdentifier("project.artifacts.add")
                .disabled(workspace.inspection == nil || !workspace.canEdit)
            }
            if expanded {
                VStack(alignment: .leading, spacing: 6) {
                    ForEach(workspace.projectCatalog.artifacts) { artifact in
                        ProjectArtifactTreeNode(workspace: workspace, artifact: artifact)
                    }
                    Button("Manage artefacts…") { editing = true }
                        .buttonStyle(.plain).font(.caption).foregroundStyle(.secondary)
                        .padding(.leading, 24)
                        .disabled(workspace.inspection == nil || !workspace.canEdit)
                }.padding(.leading, 12)
            }
        }
        .contextMenu {
            Button("Manage artefacts…") { editing = true }
                .disabled(workspace.inspection == nil || !workspace.canEdit)
        }
        .sheet(isPresented: $editing) {
            ProjectCatalogEditor(workspace: workspace)
        }
        .sheet(item: $newArtifact) { artifact in
            ProjectArtifactEditor(workspace: workspace, artifact: artifact)
        }
        .onChange(of: workspace.destination) { _, destination in
            if destination != .images { expanded = true }
        }
    }
}
