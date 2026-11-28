import Foundation

public struct DesktopPhoto: Codable, Identifiable, Sendable {
    public let id: String
    public let name: String
    public let hash: String
    public let placed: Bool
}
