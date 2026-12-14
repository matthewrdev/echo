import SwiftUI

struct WorkspaceModal: View {
    let sheet: WorkspaceSheet
    @ObservedObject var workspace: WorkspaceViewModel
    let artifacts: ArtifactViewModel
    let terrainSources: TerrainSourceLibrary
    private var compact: Bool { sheet == .surveyExport || sheet == .printExport || sheet == .modelLodExport }

    var body: some View {
        VStack(spacing: 0) {
            HStack {
                Text(sheet.title).font(.title3.bold())
                Spacer()
                if sheet == .storage {
                    Button("Refresh", systemImage: "arrow.clockwise") { workspace.loadStorage() }
                        .disabled(!workspace.canEdit)
                    Button("Clean up unused & old…", systemImage: "trash") { workspace.prepareDeletion(kind: .unused) }
                        .disabled(!workspace.canEdit || workspace.storageInventory == nil)
                    Button("Purge all generated results…", role: .destructive) {
                        workspace.prepareDeletion(kind: .allGenerated)
                    }
                    .disabled(!workspace.canEdit || workspace.storageInventory == nil)
                }
                Button("Done") { workspace.sheet = nil }.keyboardShortcut(.cancelAction)
                    .disabled(sheet == .terrain && workspace.busy)
            }.padding(.horizontal, 16).padding(.vertical, sheet == .storage ? 10 : 16)
            Divider()
            GeometryReader { bounds in
                content.frame(width: bounds.size.width, height: bounds.size.height).clipped()
            }
        }.frame(width: compact ? 510 : 1100, height: compact ? 300 : 740)
            .modifier(ProjectEditConfirmation(workspace: workspace, active: true))
            .interactiveDismissDisabled(sheet == .terrain && workspace.busy)
    }

    @ViewBuilder
    private var content: some View {
        switch sheet {
        case .coverage: DesktopCoverageView(workspace: workspace)
        case .guidedProcessing: GuidedProcessingView(workspace: workspace)
        case .refineRegion:
            ProjectArtifactEditor(workspace: workspace, artifact: workspace.regionRefinementArtifact(), refining: true)
        case .processingQueue:
            if let queue = workspace.processingQueue { ProcessingQueueView(queue: queue, workspace: workspace) }
        case .qualityReport: DesktopQualityReportView(workspace: workspace)
        case .measurement: MeshMeasurementView(workspace: workspace)
        case .photo: PhotoInspector(workspace: workspace, artifacts: artifacts)
        case .settings: ProcessingSettingsView(workspace: workspace)
        case .georeference: EmptyView()  // Presented inside the window by WorkspaceView.
        case .hints: HintEditor(workspace: workspace)
        case .storage: ArtifactStorageView(workspace: workspace)
        case .history: RunHistoryView(workspace: workspace)
        case .performance: PerformanceTraceView(workspace: workspace, model: workspace.performance)
        case .surveyExport: SurveyExportView(workspace: workspace)
        case .printExport: PrintMeshExportView(workspace: workspace)
        case .modelLodExport: ModelLodExportView(workspace: workspace)
        case .terrain: TerrainProcessingView(workspace: workspace, sources: terrainSources)
        }
    }
}
