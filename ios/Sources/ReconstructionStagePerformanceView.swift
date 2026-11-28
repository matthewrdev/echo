import EchoMobile
import SwiftUI

struct ReconstructionStagePerformanceView: View {
    let stage: ReconstructionTraceSpan
    let trace: ReconstructionTrace
    let reuse: PhoneProcessingReuse?
    @State private var kind = "operation"

    private var rows: [ReconstructionTraceStatistic] {
        trace.statistics.filter { $0.stage == stage.stage && $0.kind == kind }
            .sorted { $0.totalMilliseconds > $1.totalMilliseconds }
    }

    var body: some View {
        List {
            Section {
                LabeledContent("Elapsed", value: ProcessingDuration.format(stage.durationMilliseconds))
                LabeledContent("Status", value: stage.status.capitalized)
                if let reuse {
                    switch stage.stage {
                    case "features": LabeledContent("Reused photo features", value: "\(reuse.featurePhotos)")
                    case "matching": LabeledContent("Reused matched pairs", value: "\(reuse.matchedPairs)")
                    case "alignment": LabeledContent("Alignment", value: reuse.alignment.capitalized)
                    case "depth": LabeledContent("Reused depth maps", value: "\(reuse.depthMaps)")
                    default: EmptyView()
                    }
                }
            }
            Section {
                Picker("Detail", selection: $kind) {
                    Text("Operations").tag("operation")
                    Text("Compute").tag("compute")
                    Text("Transfers").tag("transfer")
                    Text("Waits").tag("wait")
                }
                if rows.isEmpty {
                    Text("No \(kind) events were recorded for this stage.").foregroundStyle(.secondary)
                }
                ForEach(rows) { row in
                    VStack(alignment: .leading, spacing: 6) {
                        Text(row.name).font(.headline)
                        Text("\(row.backend.uppercased()) · \(row.count) calls").font(.caption).foregroundStyle(
                            .secondary)
                        LabeledContent("Total work", value: ProcessingDuration.format(row.totalMilliseconds))
                        if let busy = row.busyMilliseconds {
                            LabeledContent("Covered time", value: ProcessingDuration.format(busy))
                        }
                        LabeledContent("Longest call", value: ProcessingDuration.format(row.maximumMilliseconds))
                        if let gpu = row.gpuMilliseconds {
                            LabeledContent("GPU execution", value: ProcessingDuration.format(gpu))
                        }
                    }.font(.subheadline)
                }
            } header: {
                Text("Operation details")
            } footer: {
                Text(
                    "Total work adds all calls, including parallel and nested work. Covered time counts overlapping calls once. GPU execution is measured separately and must not be added to elapsed time."
                )
            }
        }.navigationTitle(MobilePipelineStage(rawValue: stage.stage)?.shortTitle ?? stage.stage.capitalized)
    }
}
