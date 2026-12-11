import Foundation

public struct DesktopProcessingStatus: Codable, Sendable {
    public let projectId: String
    public let jobId: String
    public let state: String
    public let stage: String
    public let message: String
    public let runId: String?
}
