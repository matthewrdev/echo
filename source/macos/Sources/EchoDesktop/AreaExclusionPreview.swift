import EchoMaps
import EchoMobile
import Foundation

struct AreaExclusionPreview {
    let scene: MapScene
    let excluded: Int
    let missing: Int
    let total: Int

    init(filter: ProjectArtifactFilter, polygons: [ProjectGeoPolygon], photos: [Photo]) {
        let selected = polygons.filter { filter.polygonIds.contains($0.id) }
        let rings =
            (filter.boundary?.rings ?? [])
            + selected.map { polygon in
                polygon.vertices.map { ProcessingCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
            }
        let shapes = rings.map { ring in
            MapShape(
                coordinates: ring.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) },
                color: "#ef4444", opacity: 0.24)
        }
        let sets = Set(filter.imageSets)
        let scoped = photos.filter { $0.enabled && (sets.isEmpty || !sets.isDisjoint(with: $0.sets)) }
        var hits = 0
        let markers = scoped.compactMap { photo -> MapMarker? in
            guard let gps = photo.gps else { return nil }
            let point = MapCoordinate(latitude: gps.latitude, longitude: gps.longitude)
            let hit = rings.contains { Self.contains(point, ring: $0, buffer: filter.bufferMetres ?? 0) }
            if hit { hits += 1 }
            return MapMarker(id: photo.id, coordinate: point, color: hit ? "#ef4444" : "#3285f5")
        }
        excluded = hits
        missing = scoped.count - markers.count
        total = scoped.count
        let focus = markers.isEmpty ? shapes.flatMap(\.coordinates) : markers.map(\.coordinate)
        scene = MapScene(
            identity: "exclusion-\(filter.id)-\(filter.imageSets)-\(filter.polygonIds)-\(shapes.count)",
            markers: markers, shapes: shapes, focus: focus, fitMaxZoom: 17, controlBottomInset: 12)
    }

    // Match CameraExclusion in Echo.Geometry, including edges and the outward buffer.
    static func contains(_ point: MapCoordinate, ring: [ProcessingCoordinate], buffer: Double) -> Bool {
        guard let first = ring.first, let last = ring.last else { return false }
        let metres = 6371008.8 * Double.pi / 180
        let scale = metres * cos(point.latitude * .pi / 180)
        let longitude = (point.longitude - first.longitude).remainder(dividingBy: 360)
        func project(_ vertex: ProcessingCoordinate) -> CGPoint {
            CGPoint(
                x: ((vertex.longitude - first.longitude).remainder(dividingBy: 360) - longitude) * scale,
                y: (vertex.latitude - point.latitude) * metres)
        }
        var previous = project(last)
        var inside = false
        for vertex in ring {
            let next = project(vertex)
            let dx = next.x - previous.x
            let dy = next.y - previous.y
            let squared = dx * dx + dy * dy
            let t = squared == 0 ? 0 : min(1, max(0, -(previous.x * dx + previous.y * dy) / squared))
            let x = previous.x + t * dx
            let y = previous.y + t * dy
            if x * x + y * y <= buffer * buffer + 1e-12 { return true }
            if (previous.y > 0) != (next.y > 0), previous.x - dx * previous.y / dy > 0 { inside.toggle() }
            previous = next
        }
        return inside
    }
}
