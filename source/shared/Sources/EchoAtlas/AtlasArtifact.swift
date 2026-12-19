public protocol AtlasArtifact {
    var uvs: [[Double]] { get }
    var size: Int { get }
    var chartCount: Int? { get }
    var texelsPerWorldUnit: Double? { get }
    var reusedIslandCount: Int? { get }
    var sharedSwatchCount: Int? { get }
}
