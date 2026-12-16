import Foundation

public struct BoundarySnapshot: Codable, Equatable, Sendable {
    public let name: String
    public let source: String
    public let retrieved: String
    public let rings: [[ProcessingCoordinate]]
}
