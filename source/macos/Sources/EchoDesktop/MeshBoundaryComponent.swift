import Foundation

struct MeshBoundaryComponent: Encodable {
    let edgeCount: Int
    let closedLoop: Bool
    let perimeter: Double
    let centre: [Double]
    let bounds: [[Double]]
}
