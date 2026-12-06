import SwiftUI

struct PerformanceGanttView: View {
    let timeline: PerformanceGanttModel
    var originalTimings: [String: PerformanceStageTiming] = [:]
    @State private var selectedStageID: String?
    @State private var selectedStepID: String?
    @State private var search = ""

    private var selectedStage: PerformanceGanttRow? {
        timeline.stages.first { $0.id == selectedStageID }
            ?? timeline.stages.max { $0.totalMilliseconds < $1.totalMilliseconds }
    }
    private var steps: [PerformanceGanttRow] { selectedStage.map(timeline.steps) ?? [] }
    private var selectedRow: PerformanceGanttRow? { steps.first { $0.id == selectedStepID } ?? selectedStage }

    var body: some View {
        if timeline.stages.isEmpty {
            ContentUnavailableView(
                "No stage intervals recorded", systemImage: "chart.bar.xaxis",
                description: Text("Detailed timings and diagnostics still show any saved aggregates."))
        } else {
            HSplitView {
                VStack(alignment: .leading, spacing: 10) {
                    HStack {
                        Text("Run timeline").font(.headline)
                        Spacer()
                        Text("Click a stage, then an operation").font(.caption).foregroundStyle(.secondary)
                    }
                    PerformanceGanttAxis(
                        duration: timeline.document.summary.durationMilliseconds, title: "Time from run start")
                    ScrollView {
                        LazyVStack(spacing: 2) {
                            ForEach(timeline.stages) { stage in
                                PerformanceGanttBar(
                                    row: stage, start: 0, duration: timeline.document.summary.durationMilliseconds,
                                    selected: selectedStage?.id == stage.id
                                ) {
                                    selectedStageID = stage.id
                                    selectedStepID = nil
                                    search = ""
                                }
                            }
                        }
                    }.frame(height: min(315, CGFloat(timeline.stages.count) * 35))
                    Divider()
                    if let stage = selectedStage {
                        HStack {
                            Text("\(stage.title) operations").font(.headline)
                            Spacer()
                            TextField("Find an operation", text: $search)
                                .textFieldStyle(.roundedBorder).frame(maxWidth: 200)
                        }
                        Text(
                            "Expanded to this stage’s duration. Separate segments show repeated calls; gaps show when the operation was inactive."
                        )
                        .font(.caption).foregroundStyle(.secondary)
                        PerformanceGanttAxis(duration: stage.totalMilliseconds, title: "Time from stage start")
                        ScrollView {
                            LazyVStack(spacing: 2) {
                                ForEach(
                                    steps.filter { search.isEmpty || $0.title.localizedCaseInsensitiveContains(search) }
                                ) { step in
                                    PerformanceGanttBar(
                                        row: step, start: stage.intervals.first?.start ?? 0,
                                        duration: stage.totalMilliseconds, selected: selectedStepID == step.id
                                    ) {
                                        selectedStepID = step.id
                                    }
                                }
                                if steps.isEmpty {
                                    Text(
                                        stage.status == .reused
                                            ? "Reused saved results; no processing operations ran."
                                            : "No operation intervals were retained for this stage."
                                    )
                                    .foregroundStyle(.secondary).padding(20)
                                }
                            }
                        }.frame(minHeight: 100)
                    }
                    Text(
                        "Bars show elapsed intervals, including child work. Rows can overlap and should not be added together. Faded bars are reused results."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                }.padding(.trailing, 14).frame(minWidth: 490, maxWidth: .infinity, maxHeight: .infinity)
                if let row = selectedRow {
                    PerformanceGanttInspector(
                        row: row,
                        stageDuration: row.kind == .stage
                            ? timeline.document.summary.durationMilliseconds : selectedStage?.totalMilliseconds ?? 0,
                        original: originalTimings[row.stage], legacyWrapper: timeline.hasLegacyWrapper(in: row.stage))
                }
            }
        }
    }
}
