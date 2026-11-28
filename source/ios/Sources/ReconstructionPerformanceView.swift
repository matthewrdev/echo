import Charts
import EchoMobile
import SwiftUI

struct ReconstructionPerformanceView: View {
    let saved: SavedDesktopReview
    let library: FileReviewLibrary
    @State private var trace: ReconstructionTrace?
    @State private var loaded = false
    @State private var error: String?

    var body: some View {
        List {
            if let trace {
                Section("This reconstruction") {
                    Text(saved.title).font(.headline)
                    LabeledContent(
                        "Engine elapsed", value: ProcessingDuration.format(trace.summary.durationMilliseconds)
                    )
                    .accessibilityIdentifier("reconstruction-elapsed")
                    if trace.gpuMilliseconds > 0 {
                        LabeledContent("GPU execution", value: ProcessingDuration.format(trace.gpuMilliseconds))
                    }
                    Text(
                        "Measured for this run, including cache reads. Photo preparation and saving the result to your library are outside the engine trace."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                }
                Section("Stage timeline") {
                    Chart(trace.stages) { stage in
                        BarMark(
                            xStart: .value("Start (s)", stage.startMilliseconds / 1000),
                            xEnd: .value("End (s)", (stage.startMilliseconds + stage.durationMilliseconds) / 1000),
                            y: .value("Stage", title(stage.stage)))
                    }.frame(height: CGFloat(max(1, trace.stages.count)) * 28)
                        .chartXAxisLabel("Seconds from engine start")
                }
                Section("Reconstruction steps") {
                    ForEach(trace.stages) { stage in
                        NavigationLink {
                            ReconstructionStagePerformanceView(stage: stage, trace: trace, reuse: saved.review.reuse)
                        } label: {
                            HStack {
                                Label(
                                    title(stage.stage),
                                    systemImage: MobilePipelineStage(rawValue: stage.stage)?.symbol ?? "gearshape")
                                Spacer()
                                Text(ProcessingDuration.format(stage.durationMilliseconds)).monospacedDigit()
                            }
                        }.accessibilityIdentifier("trace-stage-\(stage.stage)")
                    }
                }
                Section {
                    ShareLink("Export performance trace", item: saved.performanceTraceURL)
                    Text("Echo desktop trace JSON. Operation totals can overlap; stage durations show elapsed time.")
                        .font(.caption).foregroundStyle(.secondary)
                    if trace.summary.droppedSpans > 0 {
                        Text(
                            "\(trace.summary.droppedSpans) detailed events omitted by the trace limit; aggregate timings are retained."
                        )
                        .font(.caption).foregroundStyle(.secondary)
                    }
                }
            } else if let error {
                Text(error).foregroundStyle(.red)
            } else if loaded {
                ContentUnavailableView(
                    "No recorded performance trace", systemImage: "clock",
                    description: Text(
                        "This saved run has no reconstruction timings. New on-device runs record a trace automatically."
                    ))
            } else {
                ProgressView("Loading reconstruction trace…")
            }
        }
        .navigationTitle("Performance trace").navigationBarTitleDisplayMode(.inline)
        .task(id: saved.id) {
            do { trace = try await Task.detached { try library.performanceTrace(saved) }.value } catch {
                self.error = error.localizedDescription
            }
            loaded = true
        }
    }

    private func title(_ stage: String) -> String {
        MobilePipelineStage(rawValue: stage)?.shortTitle ?? stage.capitalized
    }
}
