import Foundation

public struct FlightGeometry: Codable, Identifiable, Sendable {
    public let id: String
    public let name: String
    public let kind: String
    public let coordinates: [FlightCoordinate]
    public let altitudeMode: String
    public init(name: String, kind: String, coordinates: [FlightCoordinate], altitudeMode: String = "clampToGround") {
        id = UUID().uuidString
        self.name = name
        self.kind = kind
        self.coordinates = coordinates
        self.altitudeMode = altitudeMode
    }
}
