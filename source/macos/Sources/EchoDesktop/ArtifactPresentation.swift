import AppKit
import EchoDensity
import EchoRendering
import SceneKit

struct ArtifactPresentation {
    let id = UUID()
    let title: String
    let detail: String
    var scene: SCNScene?
    var image: NSImage?
    var depthImage: DepthImagePresentation?
    var matches: MatchPresentation?
    var features: FeaturePresentation?
    var sceneIdentity: String = ""
    var sparseInspection: SparseInspectionData?
    var cameraInspection: CameraInspectionData?
    var origin: GeoPosition?
    var metricScale = false
    var density: TexelDensity?
    var meshMode: MeshViewMode = .textured
    var holes: [SurfaceHole]?
    var fusion: FusionPresentationInfo?
    var lod: TileScene?
    var atlas: TextureAtlasPresentation?
}
