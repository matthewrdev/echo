import Foundation

public struct EchoHostJob: Codable, Identifiable, Sendable, Equatable {
    public let id: String
    public let project: String
    public let state: String
    public let submittedAt: String
    public let runId: String?
    public let stage: String?
    public let message: String?
    public let pid: Int?
    public let progress: Double?
    public let startedAt: String?
    public let finishedAt: String?
    public let workingSetBytes: Int64?
    public let threadCount: Int?

    public var startDate: Date? {
        guard let startedAt else { return nil }
        let formatter = ISO8601DateFormatter()
        if startedAt.contains(".") { formatter.formatOptions.insert(.withFractionalSeconds) }
        return formatter.date(from: startedAt)
    }

    public var isFinished: Bool { ["completed", "failed", "cancelled"].contains(state) }
    public var projectURL: URL { URL(fileURLWithPath: project) }
}
