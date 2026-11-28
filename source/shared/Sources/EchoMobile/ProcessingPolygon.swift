import Foundation

public struct ProcessingPolygon: Codable, Equatable, Sendable {
    public var id = UUID().uuidString
    public var mode = 1
    public var vertices: [ProcessingCoordinate]
    public init(vertices: [ProcessingCoordinate] = []) { self.vertices = vertices }

    public func validate() throws {
        guard mode == 0 || mode == 1, !id.isEmpty, vertices.count >= 3, vertices.count <= 100,
            Set(vertices.map { "\($0.latitude),\($0.longitude)" }).count == vertices.count,
            vertices.allSatisfy({
                $0.latitude.isFinite && abs($0.latitude) <= 85 && $0.longitude.isFinite && abs($0.longitude) <= 180
            })
        else { throw MobileError("Draw a polygon with 3–100 distinct corners.") }
        let reference = vertices[0].longitude
        let area = vertices.indices.reduce(0.0) { sum, i in
            let a = vertices[i]
            let b = vertices[(i + 1) % vertices.count]
            return sum + longitude(a.longitude, relativeTo: reference) * b.latitude - longitude(
                b.longitude, relativeTo: reference) * a.latitude
        }
        for i in vertices.indices {
            let a = vertices[i]
            let b = vertices[(i + 1) % vertices.count]
            for j in vertices.indices where j > i + 1 && !(i == 0 && j == vertices.count - 1) {
                let c = vertices[j]
                let d = vertices[(j + 1) % vertices.count]
                let abC = cross(a, b, c)
                let abD = cross(a, b, d)
                let cdA = cross(c, d, a)
                let cdB = cross(c, d, b)
                if abC * abD <= 0 && cdA * cdB <= 0 {
                    throw MobileError("Polygon edges cannot cross or touch. Undo the last corner and redraw.")
                }
            }
        }
        guard abs(area) > 1e-12 else { throw MobileError("The polygon must enclose an area.") }
    }

    public func contains(latitude: Double, longitude: Double) -> Bool {
        guard mode == 0 || mode == 1, !id.isEmpty, vertices.count >= 3, latitude.isFinite, longitude.isFinite else {
            return false
        }
        var inside = false
        for i in vertices.indices {
            let a = vertices[i]
            let b = vertices[(i + 1) % vertices.count]
            let ax = self.longitude(a.longitude, relativeTo: longitude)
            let bx = self.longitude(b.longitude, relativeTo: longitude)
            let ay = a.latitude - latitude
            let by = b.latitude - latitude
            let cross = ax * by - bx * ay
            if abs(cross) < 1e-12 && min(ax, bx) <= 0 && max(ax, bx) >= 0 && min(ay, by) <= 0 && max(ay, by) >= 0 {
                return true
            }
            if (ay > 0) != (by > 0), ax + (bx - ax) * (-ay) / (by - ay) > 0 { inside.toggle() }
        }
        return inside
    }

    private func cross(_ a: ProcessingCoordinate, _ b: ProcessingCoordinate, _ c: ProcessingCoordinate) -> Double {
        longitude(b.longitude, relativeTo: a.longitude) * (c.latitude - a.latitude)
            - (b.latitude - a.latitude) * longitude(c.longitude, relativeTo: a.longitude)
    }

    private func longitude(_ value: Double, relativeTo reference: Double) -> Double {
        (value - reference + 540).truncatingRemainder(dividingBy: 360) - 180
    }
}
