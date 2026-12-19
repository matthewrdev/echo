import Foundation

struct ProcessingForecast {
    let available: Int64?
    let preflight: ReconstructionPreflight
    var durations: [Double] = []
    var artifactBytes: [Int64] = []

    var milliseconds: Double? {
        guard !durations.isEmpty else { return nil }
        let sorted = durations.sorted()
        return (sorted[(sorted.count - 1) / 2] + sorted[sorted.count / 2]) / 2
    }

    mutating func include(_ trace: PerformanceTraceDocument) {
        guard trace.schemaVersion == 1, trace.summary.status == .completed,
            trace.summary.durationMilliseconds > 0, trace.summary.droppedSpans == 0,
            trace.summary.target == PipelineStage.export.rawValue,
            trace.reusedStages.isEmpty,
            !trace.statistics.contains(where: { $0.kind == .checkpoint && $0.reusedCount > 0 })
        else { return }
        let stages = Set(trace.spans.filter { $0.kind == .stage && $0.status == .completed }.map(\.stage))
        guard stages.isSuperset(of: PipelineStage.allCases.map(\.rawValue)) else { return }
        durations.append(trace.summary.durationMilliseconds)
    }

    static func load(project: ProjectData, root: String, runs: [RunData], client: ProjectClient) async -> Self {
        let url = URL(fileURLWithPath: root)
        let available = try? url.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey])
            .volumeAvailableCapacityForImportantUsage
        let info = ProcessInfo.processInfo
        let plan = ReconstructionPreflight(project: project, memory: info.physicalMemory, available: available)
        var result = Self(available: available, preflight: plan)
        let ids = Set(
            runs.filter { $0.target == "export" && $0.status == "completed" && plan.comparable($0.snapshot) }.map(\.id))
        guard !ids.isEmpty, !Task.isCancelled else { return result }
        if let storage = try? await client.storage(root: root) {
            for id in ids {
                let files = storage.artifacts.filter { $0.runs.contains(id) }
                if files.contains(where: { $0.stage == "export" }) {
                    result.artifactBytes.append(files.reduce(0) { $0 + $1.bytes })
                }
            }
        }
        guard !Task.isCancelled, let attempts = try? await client.performanceTraces(root: root) else { return result }
        let eligible = attempts.filter {
            ids.contains($0.runId) && $0.status == .completed
                && $0.environment?.logicalProcessors == info.processorCount
        }
        for attempt in eligible.prefix(8) {
            guard !Task.isCancelled else { break }
            if let document = try? await client.performanceTrace(root: root, run: attempt.runId, attempt: attempt.id) {
                result.include(document)
            }
        }
        return result
    }
}
