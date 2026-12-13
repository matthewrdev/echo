import Foundation

public struct EchoGlbProvenance: Codable, Sendable {
    public let projectId: String
    public let runId: String
    public let createdUtc: String?
}
