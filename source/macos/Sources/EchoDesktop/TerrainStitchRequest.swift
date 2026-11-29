import Foundation

struct TerrainStitchRequest: Encodable {
    let elevation: String
    let imagery: String
    let verticalDatum: String
    let walls: [TerrainWallRunInput]
    let gridLongEdge: Int
    let terrainTextureSize: Int
    let maxSeamErrorMetres: Double
    let attribution: String
    let bounds: TerrainBounds
}
