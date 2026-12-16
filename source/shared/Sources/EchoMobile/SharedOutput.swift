import Foundation

public struct SharedOutput: Codable, Identifiable, Equatable, Sendable {
    public var id = UUID().uuidString
    public var name: String
    public var imageIds: [String]?
    public var geoPolygonIds: [String]?
    public var geoPolygonId: String?
    public var settings: [String: SharedSetting]?
    public var filters: [SharedFilter] = []
    public var metadata: [String: String] = [:]

    public init(name: String) {
        self.name = name
        geoPolygonIds = []
    }

    public func crops(in polygons: [SharedPolygon]) -> [SharedPolygon] {
        let ids = geoPolygonIds ?? geoPolygonId.map { [$0] }
        return polygons.filter { ids?.contains($0.id) ?? true }
    }

    public static func photoID(_ url: URL) -> String {
        String(url.deletingPathExtension().lastPathComponent.suffix(64).prefix(20))
    }
}
