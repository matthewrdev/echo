import Foundation

public struct ReconstructionTrace: Decodable, Sendable {
    public let photoLinking: PhotoLinkingTrace?
    public let schemaVersion: Int
    public let summary: ReconstructionTraceSummary
    public let spans: [ReconstructionTraceSpan]
    public let statistics: [ReconstructionTraceStatistic]

    public var stages: [ReconstructionTraceSpan] {
        spans.filter { $0.kind == "stage" }.sorted { $0.startMilliseconds < $1.startMilliseconds }
    }

    public var gpuMilliseconds: Double { statistics.reduce(0) { $0 + ($1.gpuMilliseconds ?? 0) } }

    public func validate(runID: String) throws {
        let validSpans = spans.allSatisfy {
            $0.startMilliseconds.isFinite && $0.startMilliseconds >= 0
                && $0.durationMilliseconds.isFinite && $0.durationMilliseconds >= 0
        }
        guard schemaVersion == 1, summary.runId == runID,
            summary.durationMilliseconds.isFinite, summary.durationMilliseconds >= 0, validSpans
        else { throw MobileError("This reconstruction trace is invalid or belongs to a different run.") }
    }
}
