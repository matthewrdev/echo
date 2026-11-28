import Foundation

public struct ReconstructionTraceStatistic: Decodable, Identifiable, Sendable {
    public let stage: String
    public let name: String
    public let kind: String
    public let backend: String
    public let count: Int64
    public let totalMilliseconds: Double
    public let maximumMilliseconds: Double
    public let busyMilliseconds: Double?
    public let gpuMilliseconds: Double?
    public var id: String { "\(stage)/\(kind)/\(backend)/\(name)" }
}
