import SceneKit

final class GroundGridVisibility: NSObject, SCNSceneRendererDelegate {
    private let lock = NSLock()
    private weak var boundGrid: SCNNode?

    // Only the scene owner may walk the root while editing tools replace overlays.
    func bind(to scene: SCNScene?, visible: Bool) {
        let grid = scene?.rootNode.childNode(withName: "ground-grid", recursively: false)
        grid?.isHidden = !visible
        lock.withLock { boundGrid = grid }
    }

    func renderer(_ renderer: SCNSceneRenderer, updateAtTime time: TimeInterval) {
        SCNTransaction.lock()
        defer { SCNTransaction.unlock() }
        guard let grid = lock.withLock({ boundGrid }), !grid.isHidden, grid.parent === renderer.scene?.rootNode else {
            return
        }
        let centre = grid.worldPosition
        let projected = renderer.projectPoint(centre)
        let across = renderer.projectPoint(SCNVector3(centre.x + 1, centre.y, centre.z))
        let along = renderer.projectPoint(SCNVector3(centre.x, centre.y, centre.z + 1))
        let pixelsPerMetre = min(
            hypot(across.x - projected.x, across.y - projected.y),
            hypot(along.x - projected.x, along.y - projected.y))
        // Subpixel metre lines otherwise merge into a grey sheet. Fade them until
        // zoom reveals the cells; ten-metre reference lines remain faintly visible.
        grid.geometry?.firstMaterial?.transparency = opacity(pixels: pixelsPerMetre)
        grid.childNode(withName: "ground-grid-guides", recursively: false)?.geometry?.firstMaterial?.transparency =
            opacity(pixels: pixelsPerMetre * 10)
    }

    private func opacity(pixels: Double) -> CGFloat {
        let amount = min(1, max(0, (pixels - 1.5) / 2.5))
        return CGFloat(0.18 * amount * amount * (3 - 2 * amount))
    }
}
