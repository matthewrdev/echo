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
        case .alignment: return run.directory.appendingPathComponent("review.json")
        case .cloud, .fusion: name = stage.rawValue + ".json"
        case .mesh: name = "mesh.glb"
        case .texture:
            if run.review.modelBytes > 0 { return run.modelURL }
            name = "texture.glb"
        default: name = stage.rawValue
        }
        return run.directory.appendingPathComponent("stages").appendingPathComponent(name)
    }

    var body: some View {
        Group {
            if stage == .export {
                DesktopReviewDetailView(saved: saved, client: client, reviewLibrary: reviewLibrary, pairing: nil)
            } else if stage == .texture {
                MobileAtlasView(saved: saved)
            } else if [.features, .matching, .depth].contains(stage) {
                List {
                    Text(
                        stage == .matching
                            ? "Select a photo pair to inspect its correspondences."
                            : stage == .depth
                                ? "Relative depth: green is nearer, purple is farther; black has no supported depth."
                                : "Detected feature points on each prepared photograph."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    ForEach(Array(images.enumerated()), id: \.element) { index, image in
                        NavigationLink {
                            if stage == .matching {
                                MatchInspectionView(preview: image, saved: saved)
                            } else if stage == .depth {
                                DepthInspectionView(depthURL: image, saved: saved)
                            } else {
                                PhotoDetailView(url: image)
                            }
                        } label: {
                            HStack {
                                if stage == .matching {
                                    HStack(spacing: 2) {
                                        ForEach(pairPhotos(image), id: \.id) { photo in
                                            CaptureThumbnail(url: saved.photoURL(photo)).frame(width: 49, height: 72)
                                                .clipped()
                                        }
                                    }
                                } else {
                                    CaptureThumbnail(url: image).frame(width: 100, height: 72).clipped()
                                }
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
            .toolbar {
                if [.alignment, .cloud, .fusion, .mesh].contains(stage) {
                    NavigationLink {
                        CoverageInspectionView(saved: saved, stage: stage)
                    } label: {
                        Label("Coverage", systemImage: "square.grid.3x3")
                    }
                }
            }
            .task {
                do {
                    let path = Self.path(stage, in: saved)
                    if [.features, .matching, .depth].contains(stage) {
                        images = try FileManager.default.contentsOfDirectory(at: path, includingPropertiesForKeys: nil)
                            .filter {
                                $0.pathExtension.lowercased()
                                    == (stage == .matching ? "json" : stage == .depth ? "png" : "jpg")
                            }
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

    private func pairPhotos(_ url: URL) -> [DesktopPhoto] {
        url.deletingPathExtension().lastPathComponent.split(separator: "-", maxSplits: 1).compactMap { id in
            saved.review.photos.first { $0.id == id }
        }
    }

    private func imageName(_ url: URL, index: Int) -> String {
        let id = url.deletingPathExtension().lastPathComponent
        if stage == .matching {
            let photos = pairPhotos(url)
            if photos.count == 2 { return photos[0].name + " ↔ " + photos[1].name }
        }
        return saved.review.photos.first { $0.id == id }?.name ?? "Image pair \(index + 1)"
    }
}
