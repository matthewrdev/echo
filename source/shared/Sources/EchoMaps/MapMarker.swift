import Foundation

public struct MapMarker: Codable {
    public var id: String
    public var coordinate: MapCoordinate
    public var color: String
    public var selected: Bool
    public var opacity: Double

    public init(
        id: String, coordinate: MapCoordinate, color: String = "#3285f5", selected: Bool = false, opacity: Double = 1
    ) {
        self.id = id
        self.coordinate = coordinate
        self.color = color
        self.selected = selected
        self.opacity = opacity
    }
}
