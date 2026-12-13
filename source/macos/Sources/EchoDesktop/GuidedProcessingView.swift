import SwiftUI

struct GuidedProcessingView: View {
    @ObservedObject var workspace: WorkspaceViewModel

    var body: some View {
        Form {
            if let project = workspace.inspection?.project.selectingArtifact(workspace.selectedArtifactID) {
                let photos = project.images.filter(\.enabled)
                Section("Capture readiness") {
                    LabeledContent("Selected photographs", value: photos.count.formatted())
                    LabeledContent("Photographs with GPS", value: photos.filter { $0.gps != nil }.count.formatted())
                    if photos.count < 3 {
                        Text("Add at least three overlapping views for a useful first preview.").foregroundStyle(
                            .orange)
                    }
                    if !photos.contains(where: { $0.gps != nil }) {
                        Text(
                            "This capture has no photo GPS. Use local reconstruction or add surveyed control points before relying on geographic coordinates."
                        )
                    }
                    Text(
                        "Photo count and GPS do not prove sufficient overlap. Inspect a sparse preview before spending time on depth, mesh and texture."
                    )
                    .foregroundStyle(.secondary)
                    Button("Review photos and duplicate suggestions") {
                        workspace.settingsSection = .images
                        workspace.sheet = .settings
                    }
                }
                Section("1. Check the capture") {
                    Text(
                        "Use the current matching and alignment settings to build camera positions and a sparse cloud. Review unregistered photos, disconnected groups and viewing angles in the quality report."
                    )
                    Button("Build sparse preview") {
                        workspace.sheet = nil
                        workspace.start(through: .alignment)
                    }.disabled(!workspace.canRunGroups)
                }
                Section("2. Choose detail and resources") {
                    LabeledContent(
                        "Memory budget",
                        value: project.settings.processingMemoryBudgetMb == 0
                            ? "Automatic" : "\(project.settings.processingMemoryBudgetMb) MiB")
                    Text(
                        "Start with moderate detail. Higher image and depth resolutions increase processing cost. Resource budgets are limits, not runtime or peak-memory predictions."
                    )
                    Button("Adjust quality settings") {
                        workspace.settingsSection = .quality
                        workspace.sheet = .settings
                    }
                }
                Section("3. Reconstruct and inspect") {
                    Text(
                        "Compatible saved work is reused automatically. Inspect surface coverage and texture quality, then export for your intended use."
                    )
                    Button("Reconstruct textured model") {
                        workspace.sheet = nil
                        workspace.start(through: .export)
                    }.disabled(!workspace.canRunGroups)
                }
            }
        }.formStyle(.grouped)
    }
}
