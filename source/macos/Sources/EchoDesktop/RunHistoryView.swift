import SwiftUI

struct RunHistoryView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(
                "Saved results for \(workspace.selectedProjectArtifact.name). Processing controls always show the active job."
            )
            .foregroundStyle(.secondary)
            Button("Follow this artefact’s latest run") { choose("latest") }
            List(workspace.artifactRuns) { run in
                HStack {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(PipelineStage(rawValue: run.target)?.title ?? run.target).font(.headline)
                        Text("\(run.created) · \(run.id.prefix(8))").font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                    Text(run.status.capitalized)
                    Button("Quality report") {
                        workspace.qualityReportRun = run.id
                        workspace.sheet = .qualityReport
                    }
                    Button("Performance") {
                        workspace.performance.selected = ""
                        workspace.sheet = .performance
                        Task { await workspace.performance.refresh(root: workspace.root, preferredRun: run.id) }
                    }
                    Button("View results") { choose(run.id) }
                }.padding(.vertical, 5)
            }
        }.padding(20)
    }
    private func choose(_ id: String) {
        workspace.selectedRun = id
        workspace.sheet = nil
        Task { await workspace.reload() }
    }
}
