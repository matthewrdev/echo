import Foundation
import simd

struct TileNode: Decodable {
    let id: String
    let uri: String
    let bounds: [[Double]]
    let error: Double
    let triangles: Int
    let children: [TileNode]

    var tileCount: Int { 1 + children.reduce(0) { $0 + $1.tileCount } }
    var maximumLevel: Int { children.isEmpty ? 0 : 1 + (children.map(\.maximumLevel).max() ?? 0) }
    var centre: SIMD3<Double> {
        (SIMD3(bounds[0][0], bounds[0][1], bounds[0][2]) + SIMD3(bounds[1][0], bounds[1][1], bounds[1][2])) / 2
    }
    var radius: Double {
        simd_length(SIMD3(bounds[1][0], bounds[1][1], bounds[1][2]) - centre)
    }
}
