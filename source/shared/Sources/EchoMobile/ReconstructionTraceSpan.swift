import Foundation

public struct ReconstructionTraceSpan: Decodable, Identifiable, Sendable {
    public let id: Int64
    public let stage: String
    public let name: String
    public let kind: String
    public let backend: String
    public let status: String
    public let startMilliseconds: Double
    public let durationMilliseconds: Double
}
