import EchoMobile
import SwiftUI

struct RunHistoryView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var baseline: DesktopReview?
    @State private var comparison: DesktopReview?
    @State private var loadingComparison = false
    @State private var comparisonError: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(
                "Saved results for \(workspace.selectedProjectArtifact.name). Processing controls always show the active job."
            )
            .foregroundStyle(.secondary)
            Button("Follow this artefact’s latest run") { choose("latest") }
            if let comparisonError { Text(comparisonError).foregroundStyle(.red) }
            if let baseline {
                HStack {
                    Text("Comparison baseline: \(baseline.runId.prefix(8))")
                    Button("Clear comparison") {
                        self.baseline = nil
                        comparison = nil
                    }
                }
                if let comparison {
                    ScrollView { RunComparisonView(before: baseline, after: comparison).padding() }
                        .frame(maxHeight: 300)
                }
            }
            List(workspace.artifactRuns) { run in
                HStack {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(PipelineStage(rawValue: run.target)?.title ?? run.target).font(.headline)
                        HStack(spacing: 6) {
                            Text(run.displayDate).font(.callout).layoutPriority(1)
                            Text("· \(run.id.prefix(8))").font(.caption.monospaced()).foregroundStyle(.secondary)
                        }
                        .help(run.created)
                    }
                    Spacer()
                    Text(run.status.capitalized)
                    Button(baseline == nil ? "Use as baseline" : "Compare") {
                        loadingComparison = true
                        comparisonError = nil
                        Task {
                            defer { loadingComparison = false }
                            do {
                                let report = try await workspace.qualityReport(runID: run.id)
                                if baseline == nil { baseline = report } else { comparison = report }
                            } catch { comparisonError = error.localizedDescription }
                        }
                    }.disabled(loadingComparison)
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
