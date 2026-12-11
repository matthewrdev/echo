import Foundation

public struct MapEvent: Decodable {
    public let kind: String
    public let ids: [String]?
    public let coordinate: MapCoordinate?
}
