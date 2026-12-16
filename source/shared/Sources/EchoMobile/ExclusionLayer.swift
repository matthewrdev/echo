import EchoMaps
import Foundation

public struct ExclusionLayer: Identifiable {
    public let id: String
    public let name: String
    public let scope: String
    public let source: String?
    public let shapes: [MapShape]

    public init?(filter: SharedFilter, polygons: [SharedPolygon]) {
        guard filter.enabled, filter.kind == "excludeArea" else { return nil }
        let selected = polygons.filter { filter.polygonIds.contains($0.id) }
        let rings = (filter.boundary?.rings ?? []) + selected.map(\.vertices)
        guard !rings.isEmpty else { return nil }
        id = filter.id
        name = ([filter.boundary?.name].compactMap { $0 } + selected.map(\.name)).joined(separator: ", ")
        let sets = filter.imageSets.isEmpty ? "All images" : filter.imageSets.joined(separator: ", ")
        scope = sets + " · " + (filter.bufferMetres ?? 0).formatted() + " m buffer"
        source = filter.boundary.map { "\($0.source) · \($0.retrieved)" }
        shapes = rings.map { ring in
            MapShape(
                coordinates: ring.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) },
                color: "#ef4444", opacity: 0.24)
        }
    }
}
