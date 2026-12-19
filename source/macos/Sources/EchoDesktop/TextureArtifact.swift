import EchoAtlas
import Foundation

struct TextureArtifact: Decodable, AtlasArtifact {
    var uvsFile: String? = nil
    var uvs: [[Double]]
    let size: Int
    let meshFile: String?
    let chartCount: Int?
    let coverageFraction: Double?
    var gutterPixels: Int? = nil
    var texelsPerWorldUnit: Double? = nil
    var reusedIslandCount: Int? = nil
    var sharedSwatchCount: Int? = nil
}
