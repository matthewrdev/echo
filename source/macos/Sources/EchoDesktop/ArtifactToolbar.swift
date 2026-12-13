import SwiftUI

struct ArtifactToolbar: ToolbarContent {
    @ObservedObject var workspace: WorkspaceViewModel

    var body: some ToolbarContent {
        ToolbarItemGroup(placement: .primaryAction) {
            if [.alignment, .cloud, .mesh, .texture, .export].contains(workspace.selectedStage) {
                Button("View on map", systemImage: "map") { workspace.sheet = .georeference }
                    .disabled(workspace.displayedRun?.artifacts["alignment"] == nil)
                    .help("View geographic placement and export for QGIS")
            }
            ArtifactExportMenu(workspace: workspace)
            Button("Process to \(workspace.selectedStage.shortTitle)", systemImage: "play.fill") {
                workspace.start(through: workspace.selectedStage)
            }
            .disabled(
                !workspace.canEdit || (workspace.inspection?.project.images.filter(\.enabled).count ?? 0) < 2
            )
            .help("Process to \(workspace.selectedStage.shortTitle). Reuse compatible saved work.")
            Button("Stage settings", systemImage: "gearshape") {
                workspace.showProcessingSettings(for: workspace.selectedStage)
            }
            .help("\(workspace.selectedStage.shortTitle) settings")
            Menu {
                Button("Coverage strength…") {
                    workspace.qualityReportRun = workspace.displayedRun?.id
                    workspace.sheet = .coverage
                }
                .disabled(workspace.displayedRun == nil)
                Button("Measure volume…") { workspace.sheet = .measurement }
                    .disabled(workspace.displayedRun?.artifacts["mesh"] == nil)
                Button("Stitch terrain…") { workspace.sheet = .terrain }
                    .disabled(!workspace.canStitchTerrain)
                Divider()
                Button("Process all stages to GLB") { workspace.start(through: .export) }
                    .disabled(!workspace.canEdit)
                Button("Resume saved run") { workspace.resume() }
                    .disabled(!workspace.canResume)
                    .help("Keep the saved run’s settings and reuse completed work.")
                Button("Reset from this stage…") { workspace.reset(from: workspace.selectedStage) }
                    .disabled(!workspace.canEdit)
                Button("Manage generated files…") { workspace.sheet = .storage }
                Divider()
                Button("Show artifact files") { workspace.revealArtifact(workspace.selectedStage) }
                    .disabled(workspace.displayedRun?.artifacts[workspace.selectedStage.rawValue] == nil)
            } label: {
                Label("More stage actions", systemImage: "ellipsis")
            }
            .menuIndicator(.hidden).accessibilityLabel("More stage actions").help("More stage actions")
        }
    }
}
