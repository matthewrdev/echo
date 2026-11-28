import Foundation

public struct DesktopRun: Codable, Identifiable, Sendable {
    public let id: String
    public let target: String
    public let created: String
}
