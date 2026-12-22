import EchoDensity
import EchoRendering
import SceneKit
import SwiftUI

@MainActor
final class SceneViewportController: ObservableObject {
    let densityHover = TexelDensityHover()
    let orientation = SceneOrientationState()
    weak var view: ArtifactSceneView?
    func orient(_ direction: SceneViewDirection) { view?.fitArtifact(direction: direction) }
    func reset() { view?.fitArtifact() }
    func focus(on hole: SurfaceHole) {
        let centre = SCNVector3(hole.centre.x, hole.centre.y, hole.centre.z)
        let normal = SCNVector3(hole.normal.x, hole.normal.y, hole.normal.z)
        focus(on: centre, radius: hole.radius * 1.25, direction: normal)
    }
    func focus(on point: SCNVector3, radius: Double, direction: SCNVector3? = nil) {
        guard let view, let camera = view.pointOfView else { return }
        let bounds = SceneBounds(positions: [
            [point.x - radius, point.y - radius, point.z - radius],
            [point.x + radius, point.y + radius, point.z + radius],
        ])
        let front = camera.worldFront
        view.defaultCameraController.stopInertia()
        let offset = direction ?? SCNVector3(-front.x, -front.y, -front.z)
        let up = direction == nil ? camera.worldUp : (abs(offset.y) > 0.98 ? SCNVector3(0, 0, -1) : SCNVector3(0, 1, 0))
        bounds.fit(camera: camera, size: view.bounds.size, offset: offset, up: up)
        view.defaultCameraController.target = point
        view.needsInitialFit = false
    }
    func moveCamera(by offset: Int) {
        view?.moveCamera(by: offset)
        if let view { view.window?.makeFirstResponder(view) }
    }
    func handleCameraKey(_ event: NSEvent) -> Bool { view?.handleCameraKey(event) ?? false }
}
