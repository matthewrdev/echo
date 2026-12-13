import EchoMobile
import SceneKit
import SwiftUI

struct ReviewCameraComparison: View {
    let saved: SavedDesktopReview
    let photo: DesktopPhoto
    let scene: SCNScene
    let client: DesktopReviewClient
    let pairing: DesktopPairing?
    let close: () -> Void
    @State private var preview: UIImage?
    @State private var showingPhoto = false
    @State private var photoAvailable = false

    var body: some View {
        VStack(spacing: 6) {
            HStack {
                Text(photo.name).font(.caption).lineLimit(1)
                Spacer()
                Button("Deselect camera", systemImage: "xmark", action: close).labelStyle(.iconOnly)
            }
            HStack(spacing: 6) {
                Button {
                    showingPhoto = true
                } label: {
                    QualityPhotoThumbnail(url: photoAvailable ? saved.photoURL(photo) : nil)
                }.buttonStyle(.plain).accessibilityLabel("Source photograph")
                if let preview {
                    Image(uiImage: preview).resizable().scaledToFit().accessibilityLabel("Reconstructed camera view")
                }
            }.frame(height: 110)
        }.padding(10).background(.regularMaterial, in: RoundedRectangle(cornerRadius: 12))
            .sheet(isPresented: $showingPhoto) {
                ReviewPhotoView(saved: saved, photo: photo, client: client, pairing: pairing)
            }
            .task(id: photo.id) {
                preview = nil
                photoAvailable = FileManager.default.fileExists(atPath: saved.photoURL(photo).path)
                guard !Task.isCancelled,
                    let camera = saved.review.cameras.first(where: { $0.imageId == photo.id })
                else { return }
                let pose = ReviewCameraPose(
                    camera: camera, statistics: saved.review.quality?.photos.first { $0.id == photo.id })
                let comparison = SCNScene()
                for name in ["review-artifact", "review-points"] {
                    if let node = scene.rootNode.childNode(withName: name, recursively: false) {
                        comparison.rootNode.addChildNode(node.clone())
                    }
                }
                comparison.background.contents = UIColor.secondarySystemBackground
                let viewpoint = SCNNode()
                viewpoint.camera = SCNCamera()
                viewpoint.simdTransform = simd_float4x4(
                    SIMD4(SIMD3<Float>(pose.right), 0), SIMD4(-SIMD3<Float>(pose.down), 0),
                    SIMD4(-SIMD3<Float>(pose.forward), 0), SIMD4(SIMD3<Float>(pose.centre), 1))
                viewpoint.camera?.projectionDirection = .vertical
                viewpoint.camera?.fieldOfView = 2 * atan(pose.halfHeight) * 180 / .pi
                viewpoint.camera?.zNear = 0.0001
                viewpoint.camera?.zFar =
                    scene.rootNode.childNode(withName: "review-camera", recursively: false)?.camera?.zFar ?? 10000
                comparison.rootNode.addChildNode(viewpoint)
                let renderer = SCNRenderer(device: nil, options: nil)
                renderer.scene = comparison
                renderer.pointOfView = viewpoint
                renderer.autoenablesDefaultLighting = true
                preview = renderer.snapshot(
                    atTime: 0, with: CGSize(width: 480, height: 480 * pose.halfHeight / pose.halfWidth),
                    antialiasingMode: .multisampling4X)
                if !photoAvailable, let pairing,
                    let bytes = try? await client.thumbnail(run: saved.review.runId, photo: photo.id, pairing: pairing)
                {
                    try? bytes.write(to: saved.photoURL(photo), options: [.atomic, .completeFileProtectionUnlessOpen])
                    photoAvailable = FileManager.default.fileExists(atPath: saved.photoURL(photo).path)
                }
            }
    }
}
