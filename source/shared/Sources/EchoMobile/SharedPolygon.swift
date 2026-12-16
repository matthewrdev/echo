import Foundation

public struct SharedPolygon: Codable, Identifiable, Equatable, Sendable {
    public var id: String
    public var name: String
    public var vertices: [ProcessingCoordinate]
}
