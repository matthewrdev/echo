import ARKit
import CoreImage
import EchoMobile
import SwiftUI

@MainActor
final class ScanSession: NSObject, ObservableObject, ARSCNViewDelegate {
    let view = ARSCNView(frame: .zero)
    private let context = CIContext()
    @Published private(set) var photos: [ScanPhoto] = []
    @Published private(set) var triangleCount = 0
    @Published var error: String?
    @Published private(set) var ready = false
    private var photoBytes = 0

    func start() {
        guard ARWorldTrackingConfiguration.supportsSceneReconstruction(.mesh) else {
            error = "LiDAR mesh capture requires a supported device."
            return
        }
        view.delegate = self
        let config = ARWorldTrackingConfiguration()
        config.sceneReconstruction = .mesh
        view.session.run(config)
    }

    func refresh() {
        guard let frame = view.session.currentFrame, case .normal = frame.camera.trackingState else {
            ready = false
            return
        }
        ready = true
        triangleCount = frame.anchors.compactMap { $0 as? ARMeshAnchor }.reduce(0) { $0 + $1.geometry.faces.count }
    }

    func takePhoto() {
        guard let frame = view.session.currentFrame, case .normal = frame.camera.trackingState,
            let jpeg = context.jpegRepresentation(
                of: CIImage(cvPixelBuffer: frame.capturedImage), colorSpace: CGColorSpaceCreateDeviceRGB())
        else {
            error = "Wait for tracking before taking a photo."
            return
        }
        guard photos.count < 30, photoBytes + jpeg.count <= 90 * 1024 * 1024 else {
            error = "Photo limit reached. Save this scan before taking more photos."
            return
        }
        photos.append(ScanPhoto(cameraToWorld: frame.camera.transform, intrinsics: frame.camera.intrinsics, jpeg: jpeg))
        photoBytes += jpeg.count
    }

    func finish() throws -> LiDARScan {
        guard let frame = view.session.currentFrame, case .normal = frame.camera.trackingState else {
            throw MobileError("Wait for tracking before saving.")
        }
        view.session.pause()
        var result = LiDARScan(photos: photos)
        for anchor in frame.anchors {
            if let mesh = anchor as? ARMeshAnchor, mesh.geometry.faces.count > 0 {
                try ScanMeshReader.append(mesh, to: &result)
            }
        }
        return result
    }

    nonisolated func renderer(_ renderer: SCNSceneRenderer, nodeFor anchor: ARAnchor) -> SCNNode? {
        guard let mesh = anchor as? ARMeshAnchor else { return nil }
        return SCNNode(geometry: ScanMeshReader.wireframe(mesh))
    }

    nonisolated func renderer(_ renderer: SCNSceneRenderer, didUpdate node: SCNNode, for anchor: ARAnchor) {
        if let mesh = anchor as? ARMeshAnchor { node.geometry = ScanMeshReader.wireframe(mesh) }
    }

    nonisolated func session(_ session: ARSession, didFailWithError error: Error) {
        let message = error.localizedDescription
        Task { @MainActor [weak self] in
            self?.ready = false
            self?.error = message
        }
    }
}
