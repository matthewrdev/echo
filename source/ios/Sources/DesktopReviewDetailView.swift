import EchoMobile
import SceneKit
import SwiftUI

struct DesktopReviewDetailView: View {
    let saved: SavedDesktopReview
    let client: DesktopReviewClient
    let reviewLibrary: FileReviewLibrary
    let pairing: DesktopPairing?
    @StateObject private var profiler = ModelRenderingProfiler()
    @State private var scene: SCNScene?
    @State private var selected: DesktopPhoto?
    @State private var information = false
    @State private var camerasVisible = true
    @State private var showModel = false
    @State private var modelAvailable = false
    @State private var working = false
    @State private var message: String?
    @State private var operation: Task<Void, Never>?
    @State private var sceneOperation: Task<Void, Never>?

    var body: some View {
        ZStack {
            if let scene {
                ReviewViewport(
                    scene: scene, onSelect: { id in selected = saved.review.photos.first { $0.id == id } },
                    profiler: profiler)
            } else {
                ProgressView("Loading 3D review…")
            }
            if working {
                VStack {
                    ProgressView("Downloading model…")
                    Button("Cancel", role: .cancel) { operation?.cancel() }
                }.padding().background(.regularMaterial, in: RoundedRectangle(cornerRadius: 12))
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color(uiColor: .secondarySystemBackground))
        .toolbar(.hidden, for: .tabBar)
        .toolbar {
            ToolbarItemGroup(placement: .topBarTrailing) {
                Menu {
                    Toggle("Cameras", isOn: $camerasVisible)
                    if modelAvailable { Toggle("Model", isOn: $showModel) }
                    if !modelAvailable, saved.review.modelSha256 != nil, let pairing {
                        Button("Download model") { downloadModel(pairing) }.disabled(working)
                    }
                } label: {
                    Image(systemName: "square.3.layers.3d")
                }
                .accessibilityLabel("Visible layers")
                Button {
                    information = true
                } label: {
                    Image(systemName: "info.circle")
                }
                .accessibilityLabel("Run information")
                if modelAvailable {
                    ShareLink(item: saved.modelURL) { Image(systemName: "square.and.arrow.up") }
                        .accessibilityLabel("Share GLB model")
                }
            }
        }
        .sheet(isPresented: $information) {
            ReviewInformationView(
                saved: saved, client: client, reviewLibrary: reviewLibrary, pairing: pairing,
                modelAvailable: modelAvailable, profiler: profiler,
                startRecording: {
                    information = false
                    profiler.start()
                })
        }
        .overlay(alignment: .bottomLeading) {
            if profiler.recording {
                Button {
                    profiler.stop()
                    information = true
                } label: {
                    Image(systemName: "stop.circle.fill").font(.title)
                }
                .tint(.red).padding().background(.regularMaterial, in: Circle()).padding()
                .accessibilityLabel("Stop rendering trace")
            }
        }
        .overlay(alignment: .top) {
            if let message { Text(message).font(.caption).padding().background(.regularMaterial) }
        }
        .navigationTitle(saved.customName ?? saved.review.projectName)
        .navigationBarTitleDisplayMode(.inline)
        .task {
            modelAvailable = FileManager.default.fileExists(atPath: saved.modelURL.path)
            showModel = modelAvailable
            rebuild()
        }
        .onChange(of: camerasVisible) { _, _ in rebuild() }
        .onChange(of: showModel) { _, _ in rebuild() }
        .sheet(item: $selected) { photo in
            ReviewPhotoView(saved: saved, photo: photo, client: client, pairing: pairing)
        }
        .onDisappear {
            profiler.stop()
            operation?.cancel()
            sceneOperation?.cancel()
        }
    }

    private func rebuild() {
        let review = saved.review
        let url = saved.modelURL
        let wantsMesh = showModel && modelAvailable
        let showCameras = camerasVisible
        sceneOperation?.cancel()
        sceneOperation = Task {
            do {
                let mesh = try await Task.detached { wantsMesh ? try MobileMeshReader().read(url) : nil }.value
                try Task.checkCancellation()
                scene = try ReviewSceneFactory().make(review: review, mesh: mesh, camerasVisible: showCameras)
                message = nil
            } catch is CancellationError {
            } catch {
                message = error.localizedDescription
                scene = try? ReviewSceneFactory().make(review: review, mesh: nil, camerasVisible: showCameras)
            }
        }
    }

    private func downloadModel(_ pairing: DesktopPairing) {
        working = true
        message = nil
        operation = Task {
            defer { working = false }
            do {
                try await client.model(review: saved.review, pairing: pairing, destination: saved.modelURL)
                try Task.checkCancellation()
                modelAvailable = true
                showModel = true
            } catch { message = error.localizedDescription }
        }
    }
}
