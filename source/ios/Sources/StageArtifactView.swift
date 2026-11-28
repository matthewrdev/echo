import EchoMobile
import SceneKit
import SwiftUI

struct StageArtifactView: View {
    let stage: MobilePipelineStage
    let saved: SavedDesktopReview
    let client: DesktopReviewClient
    let reviewLibrary: FileReviewLibrary
    @State private var scene: SCNScene?
    @State private var error: String?
    @State private var images: [URL] = []

    static func available(_ stage: MobilePipelineStage, in run: SavedDesktopReview) -> Bool {
        if stage == .alignment { return !run.review.cameras.isEmpty }
        if stage == .export { return FileManager.default.fileExists(atPath: run.modelURL.path) }
        return FileManager.default.fileExists(atPath: path(stage, in: run).path)
    }

    static func path(_ stage: MobilePipelineStage, in run: SavedDesktopReview) -> URL {
        let name: String
        switch stage {
        case .alignment, .cloud, .fusion: name = stage.rawValue + ".json"
        case .mesh: name = "mesh.glb"
        case .texture: name = "texture.jpg"
        default: name = stage.rawValue
        }
        return run.directory.appendingPathComponent("stages").appendingPathComponent(name)
    }

    var body: some View {
        Group {
            if stage == .export {
                DesktopReviewDetailView(saved: saved, client: client, reviewLibrary: reviewLibrary, pairing: nil)
            } else if stage == .texture {
                PhotoDetailView(url: Self.path(stage, in: saved))
            } else if [.features, .matching, .depth].contains(stage) {
                List {
                    Text(
                        stage == .matching
                            ? "Candidate correspondences · up to 200 displayed per pair"
                            : stage == .depth
                                ? "Relative depth: green is nearer, purple is farther; black has no supported depth."
                                : "Detected feature points on each prepared photograph."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    ForEach(Array(images.enumerated()), id: \.element) { index, image in
                        NavigationLink {
                            PhotoDetailView(url: image)
                        } label: {
                            HStack {
                                CaptureThumbnail(url: image).frame(width: 100, height: 72).clipped()
                                Text(imageName(image, index: index))
                            }
                        }
                    }
                    if let error { Text(error).foregroundStyle(.red) }
                }
            } else {
                VStack {
                    if let scene {
                        ReviewViewport(scene: scene, onSelect: { _ in })
                    } else if error == nil {
                        ProgressView("Loading stage…")
                    }
                    Text(
                        stage == .cloud || stage == .fusion
                            ? "Up to 20,000 samples shown from this saved stage." : stage.explanation
                    )
                    .font(.caption).foregroundStyle(.secondary).padding()
                    if let error { Text(error).foregroundStyle(.red).padding() }
                    Spacer()
                }
            }
        }.navigationTitle(stage.title).navigationBarTitleDisplayMode(.inline)
            .task {
                do {
                    let path = Self.path(stage, in: saved)
                    if [.features, .matching, .depth].contains(stage) {
                        images = try FileManager.default.contentsOfDirectory(at: path, includingPropertiesForKeys: nil)
                            .sorted { $0.lastPathComponent < $1.lastPathComponent }
                    } else if [.alignment, .cloud, .fusion, .mesh].contains(stage) {
                        let run = saved
                        let currentStage = stage
                        let review = try await Task.detached {
                            if [.cloud, .fusion].contains(currentStage) {
                                return try JSONDecoder().decode(DesktopReview.self, from: Data(contentsOf: path))
                            }
                            return run.review
                        }.value
                        let mesh = try await Task.detached {
                            currentStage == .mesh ? try MobileMeshReader().read(path) : nil
                        }.value
                        scene = try ReviewSceneFactory().make(
                            review: review, mesh: mesh, camerasVisible: stage == .alignment)
                    }
                } catch { self.error = error.localizedDescription }
            }
    }

    private func imageName(_ url: URL, index: Int) -> String {
        let id = url.deletingPathExtension().lastPathComponent
        return saved.review.photos.first { $0.id == id }?.name ?? "Image pair \(index + 1)"
    }
}
