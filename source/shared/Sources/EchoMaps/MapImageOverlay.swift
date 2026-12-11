import Foundation

public struct MapImageOverlay: Codable {
    public var dataURL: String
    public var corners: [MapCoordinate]
    public var opacity: Double

    public init(dataURL: String, corners: [MapCoordinate], opacity: Double) {
        self.dataURL = dataURL
        self.corners = corners
        self.opacity = opacity
    }
}
