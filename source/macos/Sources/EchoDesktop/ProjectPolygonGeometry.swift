import MapKit

struct ProjectPolygonGeometry {
    func isValid(_ vertices: [GpsPolygonVertex]) -> Bool {
        guard vertices.count >= 3, vertices.allSatisfy(isLocated), let first = vertices.first else { return false }
        let points = vertices.map { vertex in
            CGPoint(x: longitude(vertex.longitude, near: first.longitude), y: vertex.latitude)
        }
        let area = points.indices.reduce(0.0) { sum, index in
            let next = points[(index + 1) % points.count]
            return sum + points[index].x * next.y - next.x * points[index].y
        }
        return abs(area) > 1e-12
    }

    func focus(polygon: ProjectGeoPolygon?, areas: [GpsPolygon], cameras: [MapCamera]) -> [GpsPolygonVertex] {
        if let polygon, isValid(polygon.vertices) { return polygon.vertices }
        let boundaries = areas.filter { $0.mode == .include && isValid($0.vertices) }.flatMap(\.vertices)
        if !boundaries.isEmpty { return boundaries }
        return cameras.flatMap { camera in
            ([camera.position] + camera.corners).map {
                GpsPolygonVertex(latitude: $0.latitude, longitude: $0.longitude)
            }
        }.filter(isLocated)
    }

    func mapRect(_ vertices: [GpsPolygonVertex]) -> MKMapRect? {
        let vertices = vertices.filter(isLocated)
        guard let first = vertices.first else { return nil }
        let points = vertices.map { MKMapPoint($0.coordinate) }
        let xs = points.map(\.x).sorted()
        let world = MKMapRect.world.width
        var start = xs[0]
        var largestGap = 0.0
        for index in xs.indices {
            let next = index + 1 < xs.count ? xs[index + 1] : xs[0] + world
            if next - xs[index] > largestGap {
                largestGap = next - xs[index]
                start = xs[(index + 1) % xs.count]
            }
        }
        var bounds = MKMapRect.null
        for point in points {
            let x = point.x < start ? point.x + world : point.x
            bounds = bounds.union(MKMapRect(x: x, y: point.y, width: 1, height: 1))
        }
        let padding = max(40 / MKMetersPerMapPointAtLatitude(first.latitude), max(bounds.width, bounds.height) * 0.15)
        return bounds.insetBy(dx: -padding, dy: -padding)
    }

    private func isLocated(_ vertex: GpsPolygonVertex) -> Bool {
        vertex.latitude.isFinite && vertex.longitude.isFinite
            && abs(vertex.latitude) <= 85 && abs(vertex.longitude) <= 180
    }

    private func longitude(_ value: Double, near origin: Double) -> Double {
        let delta = value - origin
        return origin + (delta > 180 ? delta - 360 : delta < -180 ? delta + 360 : delta)
    }
}
