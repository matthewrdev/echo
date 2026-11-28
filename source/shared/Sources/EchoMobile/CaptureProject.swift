import Foundation

public struct CaptureProject: Codable, Identifiable, Equatable, Sendable {
    public let id: UUID
    public var name: String
    public let created: Date

    public init(name: String) {
        id = UUID()
        self.name = name
        created = Date()
    }
}
