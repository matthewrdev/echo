import EchoMobile
import SceneKit
import SwiftUI

struct ResultThumbnail: View {
    let saved: SavedDesktopReview?
    var width: CGFloat? = 112
    var height: CGFloat = 90
    var renderMissing = true
    var didLoad: () -> Void = {}
    @State private var image: UIImage?

    var body: some View {
        Group {
            if let image {
                Image(uiImage: image).resizable().scaledToFit()
            } else {
                Image(systemName: saved == nil ? "camera" : "pyramid").font(.largeTitle).foregroundStyle(.secondary)
            }
        }
        .frame(width: width, height: height).frame(maxWidth: width == nil ? .infinity : nil)
        .background(Color(uiColor: .secondarySystemBackground))
        .clipShape(RoundedRectangle(cornerRadius: 10)).accessibilityLabel(
            saved == nil ? "No reconstruction yet" : "Latest reconstruction preview"
        )
        .task(id: "\(saved?.id ?? "none")-\(renderMissing)") {
            defer { if renderMissing && !Task.isCancelled { didLoad() } }
            guard let saved else {
                image = nil
                return
            }
            let thumbnail = saved.directory.appendingPathComponent("result-preview.png")
            if let cached = UIImage(contentsOfFile: thumbnail.path) {
                image = cached
                return
            }
            guard renderMissing else { return }
            do {
                let mesh = try await Task.detached {
                    FileManager.default.fileExists(atPath: saved.modelURL.path)
                        ? try MobileMeshReader().read(saved.modelURL) : nil
                }.value
                try Task.checkCancellation()
                let scene = try ReviewSceneFactory().make(review: saved.review, mesh: mesh, camerasVisible: false)
                let renderer = SCNRenderer(device: nil, options: nil)
                renderer.scene = scene
                renderer.pointOfView = scene.rootNode.childNode(withName: "review-camera", recursively: true)
                let rendered = renderer.snapshot(
                    atTime: 0, with: CGSize(width: 448, height: 360), antialiasingMode: .multisampling4X)
                image = rendered
                try rendered.pngData()?.write(to: thumbnail, options: .atomic)
            } catch { image = nil }
        }
    }
}
