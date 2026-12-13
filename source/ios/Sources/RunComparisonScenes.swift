import EchoMobile
import SceneKit

@MainActor
struct RunComparisonScenes {
    let before: SCNScene
    let after: SCNScene
    let camera: SCNNode

    init(before: DesktopReview, beforeMesh: MobileMesh?, after: DesktopReview, afterMesh: MobileMesh?) throws {
        self.before = try ReviewSceneFactory().make(review: before, mesh: beforeMesh, camerasVisible: false)
        self.after = try ReviewSceneFactory().make(review: after, mesh: afterMesh, camerasVisible: false)
        camera = SCNNode()
        camera.camera = SCNCamera()
        camera.camera?.zNear = 0.001
        camera.camera?.zFar = 1000
        camera.position = SCNVector3(0, 0.5, 3.5)
        camera.look(at: SCNVector3Zero)
        normalize(self.before)
        normalize(self.after)
    }

    private func normalize(_ scene: SCNScene) {
        let center =
            scene.rootNode.childNode(withName: "review-orbit-target", recursively: false)?.simdPosition ?? .zero
        let radius = max(0.001, Float((scene as? ReviewScene)?.framingRadius ?? 1))
        let root = SCNNode()
        for node in scene.rootNode.childNodes
        where ["review-artifact", "review-points", "review-cameras"].contains(node.name ?? "") {
            root.addChildNode(node)
        }
        root.simdPosition = -center / radius
        root.simdScale = SIMD3(repeating: 1 / radius)
        scene.rootNode.addChildNode(root)
    }
}
