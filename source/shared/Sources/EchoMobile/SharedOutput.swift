import Foundation

public struct SharedOutput: Codable, Identifiable, Equatable, Sendable {
    public var id = UUID().uuidString
    public var name: String
    public var imageIds: [String]?
    public var geoPolygonIds: [String]?
    public var usesClipFilters: Bool?
    public var settings: [String: SharedSetting]?
    public var filters: [SharedFilter] = []
    public var metadata: [String: String] = [:]

    public init(name: String) {
        self.name = name
        geoPolygonIds = []
    }

    public var hasExplicitClipping: Bool {
        usesClipFilters == true || filters.contains { $0.kind == "clip" }
    }

    public func crops(in polygons: [SharedPolygon]) -> [SharedPolygon] {
        if hasExplicitClipping {
            let clips = filters.filter { $0.enabled && $0.kind == "clip" }
            let included = Set(clips.filter { $0.polygonMode == "include" }.flatMap(\.polygonIds))
            let excluded = Set(clips.filter { $0.polygonMode == "exclude" }.flatMap(\.polygonIds))
            return polygons.filter { included.contains($0.id) && !excluded.contains($0.id) }
        }
        let ids = geoPolygonIds
        return polygons.filter { ids?.contains($0.id) ?? true }
    }

    public static func photoID(_ url: URL) -> String {
        String(url.deletingPathExtension().lastPathComponent.suffix(64).prefix(20))
    }
}
