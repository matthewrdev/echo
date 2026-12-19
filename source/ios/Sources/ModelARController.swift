import ARKit
import UIKit

final class ModelARController: UIViewController, ARSessionDelegate {
    private let surface = ARSCNView(frame: .zero)
    private let model = SCNNode()
    private var report: ((String) -> Void)?
    private var yaw: Float = 0

    override func loadView() {
        view = surface
        surface.session.delegate = self
        surface.scene = SCNScene()
        surface.addGestureRecognizer(UITapGestureRecognizer(target: self, action: #selector(place)))
        surface.addGestureRecognizer(UIRotationGestureRecognizer(target: self, action: #selector(rotate)))
    }

    func configure(geometry: SCNGeometry, placement: ModelPlacement, report: @escaping (String) -> Void) {
        loadViewIfNeeded()
        self.report = report
        let content = SCNNode(geometry: geometry)
        content.simdPosition = -placement.pivot
        model.addChildNode(content)
        model.isHidden = true
        surface.scene.rootNode.addChildNode(model)
    }

    func setScale(_ scale: Float) {
        model.simdScale = SIMD3(repeating: scale)
    }

    override func viewWillAppear(_ animated: Bool) {
        super.viewWillAppear(animated)
        startTracking()
    }

    private func startTracking() {
        let config = ARWorldTrackingConfiguration()
        config.planeDetection = [.horizontal]
        if ARWorldTrackingConfiguration.supportsSceneReconstruction(.mesh) {
            config.sceneReconstruction = .mesh
        }
        model.isHidden = true
        surface.session.run(config, options: [.resetTracking, .removeExistingAnchors])
    }

    override func viewWillDisappear(_ animated: Bool) {
        super.viewWillDisappear(animated)
        surface.session.pause()
    }

    @objc private func place(_ tap: UITapGestureRecognizer) {
        guard let frame = surface.session.currentFrame, case .normal = frame.camera.trackingState else {
            report?("Move the camera slowly until tracking is ready.")
            return
        }
        let point = tap.location(in: surface)
        // ARKit estimated-plane raycasts intersect the reconstructed LiDAR mesh on supported devices.
        guard let query = surface.raycastQuery(from: point, allowing: .estimatedPlane, alignment: .horizontal),
            let hit = surface.session.raycast(query).first
        else {
            report?("Scan a horizontal surface and tap again.")
            return
        }
        let position = hit.worldTransform.columns.3
        model.simdPosition = SIMD3(position.x, position.y, position.z)
        model.isHidden = false
        report?("Tap to reposition. Twist with two fingers to rotate.")
    }

    @objc private func rotate(_ gesture: UIRotationGestureRecognizer) {
        yaw -= Float(gesture.rotation)
        gesture.rotation = 0
        model.eulerAngles.y = yaw
    }

    nonisolated func session(_ session: ARSession, didFailWithError error: Error) {
        let message = error.localizedDescription
        Task { @MainActor [weak self] in self?.report?(message) }
    }

    nonisolated func sessionInterruptionEnded(_ session: ARSession) {
        Task { @MainActor [weak self] in
            guard let self, self.viewIfLoaded?.window != nil else { return }
            self.startTracking()
            self.report?("Tracking restarted. Tap a surface to place the model again.")
        }
    }
}
