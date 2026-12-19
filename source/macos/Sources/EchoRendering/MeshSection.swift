import Foundation
import simd

package struct MeshSection {
    package let start: SIMD3<Double>
    package let end: SIMD3<Double>

    package static func csv(_ lines: [MeshSection]) -> Data {
        var csv = "x1,y1,z1,x2,y2,z2\n"
        for line in lines {
            csv += "\(line.start.x),\(line.start.y),\(line.start.z),\(line.end.x),\(line.end.y),\(line.end.z)\n"
        }
        return Data(csv.utf8)
    }

    static func intersect(
        _ a: SIMD3<Double>, _ b: SIMD3<Double>, _ c: SIMD3<Double>, normal: SIMD3<Double>, level: Double
    ) -> MeshSection? {
        var first: SIMD3<Double>?
        // Half-open edges avoid counting isolated vertices and coplanar triangles.
        func edge(_ p: SIMD3<Double>, _ q: SIMD3<Double>) -> MeshSection? {
            let u = simd_dot(normal, p)
            let v = simd_dot(normal, q)
            guard (u < level) != (v < level) else { return nil }
            let point = p + (q - p) * ((level - u) / (v - u))
            if let first, first != point { return MeshSection(start: first, end: point) }
            first = point
            return nil
        }
        return edge(a, b) ?? edge(b, c) ?? edge(c, a)
    }
}
