import SwiftUI

struct ProjectArtifactTreeNode: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let artifact: ProjectArtifact
    @State private var expanded = false
    @State private var editing = false

    private var selected: Bool { workspace.selectedArtifactID == artifact.id }

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            HStack(spacing: 0) {
                Button {
                    expanded.toggle()
                } label: {
                    Image(systemName: expanded ? "chevron.down" : "chevron.right")
                        .font(.system(size: 9, weight: .semibold)).foregroundStyle(.secondary)
                        .frame(width: 24, height: 32).contentShape(Rectangle())
                }
                .accessibilityLabel("\(expanded ? "Collapse" : "Expand") \(artifact.name)")
                Button {
                    workspace.selectedArtifactID = artifact.id
                    workspace.showArtifact(workspace.selectedStage)
                    expanded = true
                } label: {
                    Label(artifact.name, systemImage: "cube")
                        .font(.subheadline.weight(.semibold)).lineLimit(1)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .frame(height: 32).contentShape(Rectangle())
                }
                .accessibilityAddTraits(selected ? .isSelected : [])
            }
            .buttonStyle(.plain)
            .background(selected ? Color.accentColor.opacity(0.09) : .clear, in: RoundedRectangle(cornerRadius: 6))
            .contextMenu {
                Button("Edit artefact…") { editing = true }
                    .disabled(!workspace.canEdit)
                Button("Settings…") {
                    workspace.selectedArtifactID = artifact.id
                    workspace.showProcessingSettings()
                }
            }
            if expanded {
                ArtifactProcessingTree(workspace: workspace, artifactID: artifact.id)
                    .padding(.leading, 12)
            }
        }
        .sheet(isPresented: $editing) {
            ProjectArtifactEditor(workspace: workspace, artifact: artifact)
        }
        .accessibilityIdentifier("project.artifact.\(artifact.id)")
        .onChange(of: selected, initial: true) { _, selected in
            if selected { expanded = true }
        }
    }
}
