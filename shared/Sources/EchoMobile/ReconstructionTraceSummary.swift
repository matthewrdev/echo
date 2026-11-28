import Foundation

public struct ReconstructionTraceSummary: Decodable, Sendable {
    public let id: String
    public let runId: String
    public let target: String
    public let status: String
    public let durationMilliseconds: Double
    public let droppedSpans: Int
}
