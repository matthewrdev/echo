import Foundation

struct TerrainWallRunInput: Encodable {
    let project: String
    let run: String
    let heightOffsetMetres: Double?
    let name: String
}
