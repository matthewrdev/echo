import Foundation

struct PerformanceGanttRow: Identifiable {
    let id: String
    let title: String
    let stage: String
    let kind: PerformanceSpanKind
    let backend: PerformanceBackend
    let status: PerformanceStatus
    let spans: [PerformanceSpan]
    let intervals: [PerformanceInterval]
    let statistic: PerformanceStatistic?
    let incomplete: Bool

    var recordedMilliseconds: Double { intervals.reduce(0) { $0 + $1.duration } }
    var coveredMilliseconds: Double? {
        if kind == .stage { return spans.first?.durationMilliseconds }
        return statistic?.busyMilliseconds ?? (spans.isEmpty ? nil : recordedMilliseconds)
    }
    var totalMilliseconds: Double { statistic?.totalMilliseconds ?? spans.reduce(0) { $0 + $1.durationMilliseconds } }
    var count: Int64 { statistic?.count ?? Int64(spans.count) }
    var lowerBound: Bool { incomplete && statistic?.busyMilliseconds == nil }
    var durationLabel: String {
        guard let coveredMilliseconds else { return "No intervals" }
        return (lowerBound ? "≥ " : "") + PerformanceDuration.format(coveredMilliseconds)
    }
    var allocatedBytes: Int64? {
        if let total = statistic?.processAllocatedBytes ?? statistic?.threadAllocatedBytes { return total }
        let samples = spans.compactMap { $0.processAllocatedBytes ?? $0.threadAllocatedBytes }
        return samples.isEmpty ? nil : samples.reduce(0, +)
    }
    var processAllocations: Bool {
        statistic?.processAllocatedBytes != nil || spans.first?.processAllocatedBytes != nil
    }
}
