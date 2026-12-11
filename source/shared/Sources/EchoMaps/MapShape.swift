import Foundation

public struct MapShape: Codable {
    public var coordinates: [MapCoordinate]
    public var color: String
    public var closed: Bool
    public var opacity: Double

    public init(coordinates: [MapCoordinate], color: String = "#ff9500", closed: Bool = true, opacity: Double = 0.15) {
        self.coordinates = coordinates
        self.color = color
        self.closed = closed
        self.opacity = opacity
    }
}
