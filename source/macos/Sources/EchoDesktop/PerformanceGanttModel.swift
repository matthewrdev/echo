import Foundation

struct PerformanceGanttModel {
    let document: PerformanceTraceDocument
    let stages: [PerformanceGanttRow]
    let legacyWrapperIDs: Set<Int64>
    private let operations: [String: [PerformanceSpan]]

    init(document: PerformanceTraceDocument) {
        self.document = document
        let children = Dictionary(
            grouping: document.spans.compactMap { $0.parentId == nil ? nil : $0 }, by: { $0.parentId! })
        // Earlier traces started a loading operation outside a nested preparation checkpoint.
        // Its interval includes the whole checkpoint; never present it as time spent reading inputs.
        legacyWrapperIDs = Set(
            document.spans.filter { span in
                span.kind == .operation && span.name.hasPrefix("Load ")
                    && (children[span.id] ?? []).contains { $0.kind == .checkpoint }
            }.map(\.id))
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
            !legacyWrapperIDs.contains($0.id) && $0.startMilliseconds <= end
                && $0.startMilliseconds + $0.durationMilliseconds >= start
        }
        let groups = Dictionary(grouping: spans, by: { "\($0.backend.rawValue)/\($0.name)" })
        let statistics = document.statistics.filter { $0.stage == stage.stage && $0.kind == .operation }
        let aggregates = Dictionary(uniqueKeysWithValues: statistics.map { ("\($0.backend.rawValue)/\($0.name)", $0) })
        let wrapperNames = Set(
            document.spans.filter { legacyWrapperIDs.contains($0.id) && $0.stage == stage.stage }.map(\.name))
        let keys = Set(groups.keys).union(
            aggregates.keys.filter { key in
                guard let statistic = aggregates[key] else { return false }
                return !wrapperNames.contains(statistic.name)
            })
        return keys.map { key in
            let calls = (groups[key] ?? []).sorted { $0.startMilliseconds < $1.startMilliseconds }
            // A legacy wrapper and a genuine loading interval can share a name. Its aggregate
            // cannot be split reliably; use only the retained genuine intervals in that case.
            let aggregate = wrapperNames.contains(calls.first?.name ?? "") ? nil : aggregates[key]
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

    func hasLegacyWrapper(in stage: String) -> Bool {
        (operations[stage] ?? []).contains { legacyWrapperIDs.contains($0.id) }
    }
}
