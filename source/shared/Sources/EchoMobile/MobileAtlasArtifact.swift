import EchoAtlas
import Foundation

/// Optional packing metadata accompanies the final textured model, whose UVs are authoritative.
public struct MobileAtlasArtifact: Decodable, AtlasArtifact {
    public var uvs: [[Double]] = []
    public let size: Int
    public let chartCount: Int?
    public let gutterPixels: Int?
    public let texelsPerWorldUnit: Double?
    public let reusedIslandCount: Int?
    public let sharedSwatchCount: Int?
    public let layout: String?
    public let coverageFraction: Double?
    public let baselineTexelsPerWorldUnit: Double?
    public let reusedPatternIslandCount: Int?
    public let sharedPatternCount: Int?
    public let vegetationChartCount: Int?
    public let vegetationTextureScale: Double?
    public let seamEdges: Int?
    public let meanSeamDifferenceBefore: Double?
    public let meanSeamDifferenceAfter: Double?

    public let semanticLabels: [SemanticLabel]?

    private typealias CodingKeys = MobileAtlasCodingKeys

    public static func read(mesh: MobileMesh, metadata: URL?, width: Int) throws -> MobileAtlasArtifact {
        let data = try metadata.map { try Data(contentsOf: $0) } ?? Data("{\"size\":\(width)}".utf8)
        var artifact = try JSONDecoder().decode(Self.self, from: data)
        artifact.uvs = mesh.textureCoordinates.withUnsafeBytes { bytes in
            stride(from: 0, to: bytes.count, by: 8).map { offset in
                (0..<2).map { component in
                    Double(
                        Float(
                            bitPattern: UInt32(
                                littleEndian: bytes.loadUnaligned(
                                    fromByteOffset: offset + component * 4, as: UInt32.self))))
                }
            }
        }
        return artifact
    }
}
