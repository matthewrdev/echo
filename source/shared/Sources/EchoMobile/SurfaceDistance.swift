import SceneKit
import SwiftUI

@MainActor
public final class SurfaceDistance: ObservableObject {
    private let markers = SCNNode()
    @Published public private(set) var start: SIMD3<Float>?
    @Published public private(set) var distance: Float?

    public init() {
        markers.name = "surface-distance"
    }

    public var awaitingEnd: Bool { start != nil && distance == nil }

    public func clear() {
        markers.removeFromParentNode()
        for marker in markers.childNodes { marker.removeFromParentNode() }
        start = nil
        distance = nil
    }

    @discardableResult
    public func pick(
        at location: CGPoint, in view: SCNView, artifactName: String, starting: Bool, backFaces: Bool
    ) -> Bool {
        guard starting || awaitingEnd, let scene = view.scene,
            let artifact = scene.rootNode.childNode(withName: artifactName, recursively: false),
            !artifact.isHidden,
            let hit = view.hitTest(location, options: [.rootNode: artifact, .backFaceCulling: !backFaces]).first,
            let elements = hit.node.geometry?.elements, elements.indices.contains(hit.geometryIndex),
            elements[hit.geometryIndex].primitiveType == .triangles
        else { return false }

        let position = hit.worldCoordinates
        let point = SIMD3<Float>(Float(position.x), Float(position.y), Float(position.z))
        let screen = view.projectPoint(position)
        let offset = view.unprojectPoint(SCNVector3(screen.x + 5, screen.y, screen.z))
        let radius = simd_distance(point, SIMD3(Float(offset.x), Float(offset.y), Float(offset.z)))
        guard radius.isFinite, radius > 0 else { return false }

        if starting {
            clear()
            scene.rootNode.addChildNode(markers)
            start = point
        } else {
            guard let start, markers.parent === scene.rootNode else { return false }
            let delta = point - start
            let length = simd_length(delta)
            guard length.isFinite, length > 0 else { return false }
            let line = SCNCylinder(radius: CGFloat(radius * 0.26), height: CGFloat(length))
            let segment = add(line, at: start + delta / 2)
            segment.simdOrientation = simd_quatf(from: SIMD3(0, 1, 0), to: delta / length)
            distance = length
        }
        add(SCNSphere(radius: CGFloat(radius)), at: point)
        return true
    }

    @discardableResult
    private func add(_ geometry: SCNGeometry, at point: SIMD3<Float>) -> SCNNode {
        let material = SCNMaterial()
        material.lightingModel = .constant
        material.diffuse.contents = CGColor(red: 1, green: 0.81, blue: 0.08, alpha: 1)
        material.readsFromDepthBuffer = false
        material.writesToDepthBuffer = false
        geometry.materials = [material]
        let node = SCNNode(geometry: geometry)
        node.simdPosition = point
        node.renderingOrder = 105
        markers.addChildNode(node)
        return node
    }
}
