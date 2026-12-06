import Foundation

struct PerformanceInterval: Equatable {
    let start: Double
    let end: Double

    var duration: Double { max(0, end - start) }

    static func merged(_ intervals: [PerformanceInterval]) -> [PerformanceInterval] {
        var result: [PerformanceInterval] = []
        for interval in intervals.sorted(by: { $0.start < $1.start }) {
            guard interval.start.isFinite, interval.end.isFinite, interval.end >= interval.start else { continue }
            if let last = result.last, interval.start <= last.end {
                result[result.count - 1] = PerformanceInterval(start: last.start, end: max(last.end, interval.end))
            } else {
                result.append(interval)
            }
        }
        return result
    }
}
