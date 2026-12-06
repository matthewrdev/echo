import SwiftUI

struct PerformanceGanttInspector: View {
    let row: PerformanceGanttRow
    let stageDuration: Double
    let original: PerformanceStageTiming?
    let legacyWrapper: Bool
    @State private var selectedCall: Int64?
    @State private var callLimit = 30

    private var call: PerformanceSpan? {
        row.spans.first { $0.id == selectedCall } ?? (row.spans.count == 1 ? row.spans.first : nil)
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Text(row.kind == .stage ? "STAGE DETAILS" : "OPERATION DETAILS")
                    .font(.caption2.weight(.semibold)).foregroundStyle(.secondary)
                Text(row.title).font(.title3.bold()).textSelection(.enabled)
                HStack {
                    Text(row.status.rawValue.capitalized)
                    Spacer()
                    Text(row.backend.rawValue.uppercased())
                }.font(.caption).foregroundStyle(.secondary)
                Text(row.durationLabel).font(.system(size: 28, weight: .semibold, design: .rounded)).monospacedDigit()
                Text(
                    "Elapsed time covered by this \(row.kind == .stage ? "stage" : "operation"). Overlapping calls count once."
                )
                .font(.caption).foregroundStyle(.secondary)
                if let covered = row.coveredMilliseconds, stageDuration > 0 {
                    metric(
                        "Share of \(row.kind == .stage ? "run" : "stage")",
                        (covered / stageDuration).formatted(.percent.precision(.fractionLength(1))))
                }
                if row.kind != .stage {
                    metric("Calls", row.count.formatted())
                    metric("Sum of call durations", PerformanceDuration.format(row.totalMilliseconds))
                    Text("The sum includes concurrent and nested work; it is not extra run time.")
                        .font(.caption).foregroundStyle(.secondary)
                }
                if let allocated = row.allocatedBytes {
                    metric(
                        "Cumulative allocations",
                        ByteCountFormatter.string(fromByteCount: allocated, countStyle: .binary))
                    Text(
                        "\(row.processAllocations ? "Process-wide" : "Calling-thread") allocations, including child work. This is not peak or retained memory."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                }
                if let cpu = row.statistic?.processCpuMilliseconds ?? row.spans.first?.processCpuMilliseconds {
                    metric("Process CPU time", PerformanceDuration.format(cpu))
                }
                if let gc = row.statistic?.gcPauseMilliseconds ?? row.spans.first?.gcPauseMilliseconds {
                    metric("GC pauses", PerformanceDuration.format(gc))
                }
                if row.status == .reused {
                    Text("This bar measures checkpoint reuse in this attempt.").font(.caption)
                    if let original {
                        metric("Original processing", PerformanceDuration.format(original.milliseconds))
                    }
                }
                if legacyWrapper {
                    Label(
                        "This older trace wrapped processing inside an input-loading timer. That misleading wrapper is excluded from the operation chart; its child operations remain visible.",
                        systemImage: "info.circle"
                    )
                    .font(.caption).foregroundStyle(.secondary)
                }
                if row.incomplete {
                    Label(
                        "Some call intervals were not retained. Bars show only recorded intervals; covered time uses the full aggregate when available.",
                        systemImage: "exclamationmark.triangle"
                    )
                    .font(.caption).foregroundStyle(.orange)
                }
                Divider()
                if let call {
                    HStack {
                        Text("Selected call").font(.headline)
                        Spacer()
                        if row.spans.count > 1 {
                            Button("Clear") { selectedCall = nil }.controlSize(.small)
                        }
                    }
                    metric("Started in run", PerformanceDuration.format(call.startMilliseconds))
                    metric("Duration", PerformanceDuration.format(call.durationMilliseconds))
                    metric("Status", call.status.rawValue.capitalized)
                    if let items = call.items { metric("Work", "\(items.formatted()) \(call.unit)") }
                    if let gpu = call.gpuMilliseconds { metric("GPU time", PerformanceDuration.format(gpu)) }
                    if let detail = call.detail, !detail.isEmpty { Text(detail).font(.callout).textSelection(.enabled) }
                    Divider()
                }
                if row.kind == .stage {
                    Text("Select an operation bar to inspect its calls and recorded progress.").font(.callout)
                        .foregroundStyle(.secondary)
                } else if !row.spans.isEmpty {
                    Text("Recorded calls").font(.headline)
                    Text("Start within run · duration").font(.caption).foregroundStyle(.secondary)
                    ForEach(row.spans.prefix(callLimit)) { span in
                        Button {
                            selectedCall = span.id
                        } label: {
                            HStack {
                                Text(PerformanceDuration.format(span.startMilliseconds))
                                Spacer()
                                Text(PerformanceDuration.format(span.durationMilliseconds))
                                Image(systemName: "chevron.right").font(.caption2)
                            }
                            .font(.caption.monospacedDigit()).padding(7)
                            .background(
                                selectedCall == span.id
                                    ? Color.accentColor.opacity(0.12) : Color.secondary.opacity(0.05),
                                in: RoundedRectangle(cornerRadius: 5))
                        }.buttonStyle(.plain)
                    }
                    if row.spans.count > callLimit {
                        Button("Show more calls") { callLimit += 30 }
                    }
                }
            }.padding(18)
        }
        .frame(minWidth: 270, idealWidth: 300, maxWidth: 360)
        .background(Color(nsColor: .controlBackgroundColor))
        .onChange(of: row.id) { _, _ in
            selectedCall = nil
            callLimit = 30
        }
    }

    private func metric(_ title: String, _ value: String) -> some View {
        HStack(alignment: .firstTextBaseline) {
            Text(title).foregroundStyle(.secondary)
            Spacer(minLength: 8)
            Text(value).monospacedDigit().textSelection(.enabled)
        }.font(.caption)
    }
}
