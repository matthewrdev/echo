import Foundation

struct PerformanceGanttModel {
    let document: PerformanceTraceDocument
    let stages: [PerformanceGanttRow]
    private let operations: [String: [PerformanceSpan]]

    init(document: PerformanceTraceDocument) {
        self.document = document
        operations = Dictionary(grouping: document.spans.filter { $0.kind == .operation }, by: \.stage)
        stages = document.spans.filter { $0.kind == .stage }
            .sorted { $0.startMilliseconds < $1.startMilliseconds }
            .map { span in
                PerformanceGanttRow(
                    id: "stage-\(span.id)", title: PipelineStage(rawValue: span.stage)?.shortTitle ?? span.name,
                    stage: span.stage, kind: .stage, backend: span.backend,
                    status: document.isReused(span) ? .reused : span.status, spans: [span],
                    intervals: [
                        PerformanceInterval(
                            start: span.startMilliseconds,
                            end: span.startMilliseconds + max(0, span.durationMilliseconds))
                    ],
                    statistic: nil, incomplete: false)
            }
    }

    func steps(in stage: PerformanceGanttRow) -> [PerformanceGanttRow] {
        let start = stage.intervals.first?.start ?? 0
        let end = stage.intervals.last?.end ?? document.summary.durationMilliseconds
        let spans = (operations[stage.stage] ?? []).filter {
            $0.startMilliseconds <= end
                && $0.startMilliseconds + $0.durationMilliseconds >= start
        }
        let groups = Dictionary(grouping: spans, by: { "\($0.backend.rawValue)/\($0.name)" })
        let statistics = document.statistics.filter { $0.stage == stage.stage && $0.kind == .operation }
        let aggregates = Dictionary(uniqueKeysWithValues: statistics.map { ("\($0.backend.rawValue)/\($0.name)", $0) })
        let keys = Set(groups.keys).union(aggregates.keys)
        return keys.map { key in
            let calls = (groups[key] ?? []).sorted { $0.startMilliseconds < $1.startMilliseconds }
            let aggregate = aggregates[key]
            let intervals = PerformanceInterval.merged(
                calls.map {
                    PerformanceInterval(
                        start: max(start, $0.startMilliseconds),
                        end: min(end, $0.startMilliseconds + max(0, $0.durationMilliseconds)))
                })
            let incomplete = aggregate.map { $0.count > calls.count } ?? (document.summary.droppedSpans > 0)
            let status: PerformanceStatus
            if calls.contains(where: { $0.status == .failed }) || (aggregate?.failedCount ?? 0) > 0 {
                status = .failed
            } else if calls.contains(where: { $0.status == .running }) {
                status = .running
            } else if let aggregate, aggregate.count > 0, aggregate.reusedCount == aggregate.count {
                status = .reused
            } else {
                status = calls.first?.status ?? .completed
            }
            return PerformanceGanttRow(
                id: "\(stage.id)/\(key)", title: calls.first?.name ?? aggregate?.name ?? key,
                stage: stage.stage, kind: .operation, backend: calls.first?.backend ?? aggregate?.backend ?? .mixed,
                status: status, spans: calls, intervals: intervals, statistic: aggregate, incomplete: incomplete)
        }.sorted {
            let first = $0.intervals.first?.start ?? .infinity
            let second = $1.intervals.first?.start ?? .infinity
            return first == second ? $0.title < $1.title : first < second
        }
    }
}
