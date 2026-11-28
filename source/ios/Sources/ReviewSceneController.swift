import EchoMobile
import SceneKit
import UIKit

final class ReviewSceneController: NSObject {
    var onSelect: (String) -> Void
    private weak var view: SCNView?
    private var target = SIMD3<Float>(repeating: 0)
    private var initialDistance: Float = 1
    private var lastZoom = 0
    private var lastReset = 0
    private var initialTarget = SIMD3<Float>(repeating: 0)
    private var angle = ReviewViewAngle.perspective

    init(onSelect: @escaping (String) -> Void) { self.onSelect = onSelect }

    func attach(_ view: SCNView) {
        self.view = view
        let orbit = UIPanGestureRecognizer(target: self, action: #selector(drag(_:)))
        orbit.maximumNumberOfTouches = 1
        let pan = UIPanGestureRecognizer(target: self, action: #selector(pan(_:)))
        pan.minimumNumberOfTouches = 2
        pan.maximumNumberOfTouches = 2
        view.addGestureRecognizer(orbit)
        view.addGestureRecognizer(pan)
        view.addGestureRecognizer(UIPinchGestureRecognizer(target: self, action: #selector(pinch(_:))))
        let tap = UITapGestureRecognizer(target: self, action: #selector(select(_:)))
        tap.require(toFail: orbit)
        tap.require(toFail: pan)
        view.addGestureRecognizer(tap)
    }

    func display(_ scene: SCNScene, angle requested: ReviewViewAngle, zoom: Int, reset: Int) {
        guard let view else { return }
        if view.scene !== scene {
            view.scene = scene
            view.pointOfView = scene.rootNode.childNode(withName: "review-camera", recursively: false)
            target =
                scene.rootNode.childNode(withName: "review-orbit-target", recursively: false)?.simdPosition ?? .zero
            let offset = (view.pointOfView?.simdPosition ?? SIMD3(0, 0, 1)) - target
            initialDistance = max(0.001, simd_length(offset))
            initialTarget = target
            angle = .perspective
            lastZoom = zoom
            lastReset = reset
        }
        if lastReset != reset {
            target = initialTarget
            if let camera = view.pointOfView {
                camera.simdPosition = target - camera.simdWorldFront * initialDistance
            }
            lastReset = reset
        }
        if requested != angle {
            angle = requested
            switch requested {
            case .perspective:
                setAngle(yaw: 0.55, pitch: 0.3)
            case .front:
                setAngle(yaw: 0, pitch: 0)
            case .side:
                setAngle(yaw: .pi / 2, pitch: 0)
            case .top:
                setAngle(yaw: 0, pitch: 1.55)
            }
        }
        if zoom != lastZoom {
            zoomCamera(by: pow(1.3, Float(zoom - lastZoom)))
            lastZoom = zoom
        }
    }

    @objc private func drag(_ gesture: UIPanGestureRecognizer) {
        guard let view, let camera = view.pointOfView else { return }
        if gesture.state == .began,
            let artifact = view.scene?.rootNode.childNode(withName: "review-artifact", recursively: false),
            let hit = view.hitTest(
                gesture.location(in: view), options: [.rootNode: artifact, .backFaceCulling: false]
            ).first
        {
            // Picking a pivot must not re-aim the camera or jump the model.
            target = SIMD3(hit.worldCoordinates.x, hit.worldCoordinates.y, hit.worldCoordinates.z)
        }
        let delta = gesture.translation(in: view)
        camera.simdWorldTransform = TurntableOrbit.rotate(
            transform: camera.simdWorldTransform, pivot: target, delta: SIMD2(Float(delta.x), -Float(delta.y)))
        gesture.setTranslation(.zero, in: view)
    }

    @objc private func pan(_ gesture: UIPanGestureRecognizer) {
        guard let camera = view?.pointOfView else { return }
        let delta = gesture.translation(in: view)
        let scale = simd_length(camera.simdPosition - target) * 0.002
        let translation =
            camera.simdWorldRight * (-Float(delta.x) * scale) + camera.simdWorldUp * (Float(delta.y) * scale)
        target += translation
        camera.simdPosition += translation
        gesture.setTranslation(.zero, in: view)
    }

    @objc private func pinch(_ gesture: UIPinchGestureRecognizer) {
        zoomCamera(by: Float(gesture.scale))
        gesture.scale = 1
    }

    @objc private func select(_ gesture: UITapGestureRecognizer) {
        guard let view else { return }
        for hit in view.hitTest(gesture.location(in: view), options: [.searchMode: SCNHitTestSearchMode.all.rawValue]) {
            if let name = hit.node.name, name != "review-artifact" {
                onSelect(name)
                return
            }
        }
    }

    private func setAngle(yaw: Float, pitch: Float) {
        guard let camera = view?.pointOfView else { return }
        let distance = max(initialDistance * 0.005, simd_length(camera.simdPosition - target))
        camera.simdPosition = target + SIMD3(sin(yaw) * cos(pitch), sin(pitch), cos(yaw) * cos(pitch)) * distance
        camera.look(at: SCNVector3(target), up: SCNVector3(0, 1, 0), localFront: SCNVector3(0, 0, -1))
    }

    private func zoomCamera(by scale: Float) {
        guard let camera = view?.pointOfView, scale.isFinite, scale > 0 else { return }
        let offset = camera.simdPosition - target
        let distance = simd_length(offset)
        guard distance > 0 else { return }
        let next = min(initialDistance * 100, max(initialDistance * 0.005, distance / scale))
        camera.simdPosition = target + offset * (next / distance)
    }
}
