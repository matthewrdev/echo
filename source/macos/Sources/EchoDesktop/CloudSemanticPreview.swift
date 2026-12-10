import SceneKit

/// Dense-cloud semantic cells ready to display, with the label of every saved cell counted.
struct CloudSemanticPreview {
    let geometry: SCNGeometry
    let displayed: Int
    let labelCounts: [SemanticLabel: Int]
}
