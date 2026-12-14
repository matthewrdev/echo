import SwiftUI

struct ProcessingProgressView: View {
    @ObservedObject var engine: NativeAlignmentEngine
    let target: String
    private var stages: [MobilePipelineStage] {
        Array(
            MobilePipelineStage.allCases.prefix(
                through: MobilePipelineStage.allCases.firstIndex { $0.rawValue == target }
                    ?? (MobilePipelineStage.allCases.count - 1)))
    }

    var body: some View {
        Section {
            TimelineView(.periodic(from: .now, by: 1)) { context in
                HStack {
                    Text(
                        engine.stage == "preparing"
                            ? "Preparing photos"
                            : "Stage \((stages.firstIndex { $0.rawValue == engine.stage } ?? 0) + 1) of \(stages.count)"
                    ).font(.headline)
                        .accessibilityIdentifier("processing-state")
                        .accessibilityValue(engine.working ? "running" : engine.saved != nil ? "completed" : "stopped")
                    Spacer()
                    Text(
                        duration(
                            (engine.finishedAt ?? context.date).timeIntervalSince(engine.startedAt ?? context.date))
                    ).monospacedDigit().foregroundStyle(.secondary)
                }
            }
            if engine.dutyPercent == 0 {
                Label("Paused to cool. Resumes automatically.", systemImage: "thermometer.medium")
                    .foregroundStyle(.orange)
            } else if engine.dutyPercent < 100 {
                Label("Reducing speed to limit heat", systemImage: "thermometer.medium")
                    .font(.subheadline).foregroundStyle(.secondary)
            }
            Text(engine.message).font(.subheadline).accessibilityIdentifier("engine-status")
            if engine.total > 0 {
                ProgressView(value: Double(min(engine.completed, engine.total)), total: Double(engine.total))
                Text("\(engine.completed.formatted()) / \(engine.total.formatted()) \(engine.unit)").font(.caption)
                    .monospacedDigit()
            }
            ForEach(stages) { stage in
                HStack(spacing: 12) {
                    if engine.finishedStages.contains(stage.rawValue) {
                        Image(systemName: "checkmark.circle.fill").foregroundStyle(.green).frame(width: 22)
                    } else if engine.stage == stage.rawValue && engine.working {
                        ProgressView().frame(width: 22)
                    } else {
                        Image(
                            systemName: engine.stage == stage.rawValue && !engine.working
                                ? "exclamationmark.circle" : "circle"
                        ).foregroundStyle(.secondary).frame(width: 22)
                    }
                    Label(stage.shortTitle, systemImage: stage.symbol)
                    Spacer()
                    if let elapsed = engine.stageDurations[stage.rawValue] {
                        Text(duration(elapsed)).font(.caption).monospacedDigit().foregroundStyle(.secondary)
                    }
                }.accessibilityIdentifier("progress-" + stage.rawValue)
            }
            if engine.working { Button("Cancel processing", role: .cancel) { engine.cancel() } }
        }
        Section {
            DisclosureGroup("Activity log (\(engine.activity.count))") {
                ForEach(engine.activity.reversed()) { entry in
                    VStack(alignment: .leading, spacing: 3) {
                        Text(entry.date.formatted(date: .omitted, time: .standard)).font(.caption2).foregroundStyle(
                            .secondary)
                        Text(entry.message).font(.caption).textSelection(.enabled)
                    }
                }
            }
        }
    }

    private func duration(_ seconds: TimeInterval) -> String {
        let seconds = max(0, Int(seconds))
        return String(format: "%d:%02d", seconds / 60, seconds % 60)
    }
}
