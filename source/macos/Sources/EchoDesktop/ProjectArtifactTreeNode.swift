import SwiftUI

struct ProjectArtifactTreeNode: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let artifact: ProjectArtifact
    @State private var expanded = false
    @State private var editing = false
    @State private var confirmingRemoval = false

    private var selected: Bool { workspace.selectedArtifactID == artifact.id }

    private func regionLink(_ destination: WorkspaceDestination, title: String, symbol: String) -> some View {
        let active = selected && workspace.destination == destination
        return Button {
            workspace.selectedArtifactID = artifact.id
            workspace.destination = destination
        } label: {
            HStack {
                Label(title, systemImage: symbol).labelStyle(WorkspaceTreeLabelStyle())
                Spacer()
                if destination == .regionImages, selected, let count = workspace.regionCount {
                    Text(count.formatted()).monospacedDigit().foregroundStyle(.secondary)
                }
            }
            .font(.subheadline.weight(.semibold)).padding(.leading, 24).padding(.trailing, 8)
            .frame(height: 32).contentShape(Rectangle())
            .background(active ? Color.accentColor.opacity(0.15) : Color.clear, in: RoundedRectangle(cornerRadius: 6))
        }.buttonStyle(.plain).padding(.leading, 12)
    }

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
                    workspace.destination = .overview
                    expanded = true
                } label: {
                    Label(artifact.name, systemImage: "cube").labelStyle(WorkspaceTreeLabelStyle())
                        .font(.subheadline.weight(.semibold)).lineLimit(1)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .frame(height: 32).contentShape(Rectangle())
                }
                .accessibilityAddTraits(selected ? .isSelected : [])
                if workspace.workingRun?.artifactID == artifact.id {
                    ProgressView().controlSize(.small).padding(.trailing, 8)
                        .accessibilityLabel("Processing \(artifact.name)")
                        .help(workspace.workingRun?.progress?.message ?? "Processing")
                }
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
                Divider()
                Button("Remove artefact…", role: .destructive) { confirmingRemoval = true }
                    .disabled(!workspace.canEdit || artifact.id == "default")
            }
            if expanded {
                regionLink(.overview, title: "Overview", symbol: "map")
                ArtifactFiltersTree(workspace: workspace, artifact: artifact).padding(.leading, 12)
                regionLink(.regionImages, title: "Images", symbol: "photo.on.rectangle.angled")
                ArtifactProcessingTree(workspace: workspace, artifactID: artifact.id)
                    .padding(.leading, 12)
            }
        }
        .sheet(isPresented: $editing) {
            ProjectArtifactEditor(workspace: workspace, artifact: artifact)
        }
        .alert("Remove ‘\(artifact.name)’?", isPresented: $confirmingRemoval) {
            Button("Cancel", role: .cancel) {}
            Button("Remove artefact", role: .destructive) { workspace.removeArtifact(artifact.id) }
        } message: {
            Text(
                "This removes the artefact and its filter settings from the project. Photos, saved runs and generated files are kept."
            )
        }
        .accessibilityIdentifier("project.artifact.\(artifact.id)")
        .onChange(of: selected, initial: true) { _, selected in
            if selected { expanded = true }
        }
    }
}
