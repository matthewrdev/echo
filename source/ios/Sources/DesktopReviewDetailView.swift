import ARKit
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
    @State private var augmented = false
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
                    scene: scene,
                    onSelect: { id in selected = selected?.id == id ? nil : saved.review.photos.first { $0.id == id } },
                    additionalControls: AnyView(viewerActions), profiler: profiler,
                    measurementMetric: showModel ? EchoGlbMetadata(review: saved.review).scaleKnown : nil
                ).id(ObjectIdentifier(scene))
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
                if !modelAvailable, saved.review.modelSha256 != nil, let pairing {
                    Button("Download model") { downloadModel(pairing) }.disabled(working)
                }
                Button {
                    information = true
                } label: {
                    Image(systemName: "info.circle")
                }
                .accessibilityLabel("Run information")
                NavigationLink {
                    MobileQualityReportView(saved: saved)
                } label: {
                    Image(systemName: "doc.text.magnifyingglass")
                }
                .accessibilityLabel("Quality report")
                NavigationLink {
                    CoverageInspectionView(saved: saved)
                } label: {
                    Image(systemName: "square.grid.3x3")
                }
                .accessibilityLabel("Coverage")
                if modelAvailable {
                    NavigationLink {
                        ModelEditingView(saved: saved, library: reviewLibrary)
                    } label: {
                        Image(systemName: "slider.horizontal.3")
                    }
                    .accessibilityLabel("Edit and measure model")
                    NavigationLink {
                        ModelExportView(saved: saved, library: reviewLibrary)
                    } label: {
                        Image(systemName: "square.and.arrow.up")
                    }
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
        .overlay(alignment: .bottomLeading) {
            if let selected, let scene {
                ReviewCameraComparison(saved: saved, photo: selected, scene: scene, client: client, pairing: pairing) {
                    self.selected = nil
                }.frame(maxWidth: 480).padding(.leading, 12).padding(.trailing, 82).padding(.bottom, 12)
            }
        }
        .onChange(of: selected?.id) { _, _ in
            guard let cameras = scene?.rootNode.childNode(withName: "review-cameras", recursively: false) else {
                return
            }
            for node in cameras.childNodes {
                let color = node.name == selected?.id ? UIColor.systemCyan : UIColor.systemOrange
                node.geometry?.firstMaterial?.diffuse.contents = color
                node.scale = node.name == selected?.id ? SCNVector3(2, 2, 2) : SCNVector3(1, 1, 1)
                for child in node.childNodes { child.geometry?.firstMaterial?.diffuse.contents = color }
            }
        }
        .onDisappear {
            profiler.stop()
            operation?.cancel()
            sceneOperation?.cancel()
        }
    }

    @ViewBuilder
    private var viewerActions: some View {
        if !profiler.recording, ARWorldTrackingConfiguration.isSupported,
            let node = scene?.rootNode.childNode(withName: "review-artifact", recursively: false),
            let geometry = node.geometry,
            let placement = ModelPlacement(
                minimum: SIMD3<Float>(node.boundingBox.min), maximum: SIMD3<Float>(node.boundingBox.max),
                metric: EchoGlbMetadata(review: saved.review).scaleKnown)
        {
            Button {
                augmented = true
            } label: {
                Image(systemName: "arkit").frame(width: 44, height: 44)
            }
            .accessibilityLabel("Inspect in augmented reality")
            .fullScreenCover(isPresented: $augmented) { ModelARView(geometry: geometry, placement: placement) }
        }
        if profiler.recording {
            Button {
                profiler.stop()
                information = true
            } label: {
                Image(systemName: "stop.circle.fill").font(.title)
            }
            .tint(.red)
            .accessibilityLabel("Stop rendering trace")
        } else if saved.review.georeferenced {
            NavigationLink {
                ReviewMapView(saved: saved)
            } label: {
                Image(systemName: "map").frame(width: 44, height: 44)
            }

            .accessibilityLabel("Model on map")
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
                let metric = EchoGlbMetadata(review: review).scaleKnown
                let density = await Task.detached { mesh.flatMap { ReviewDensity(mesh: $0, metric: metric) } }.value
                try Task.checkCancellation()
                let loaded = try ReviewSceneFactory().make(review: review, mesh: mesh, camerasVisible: showCameras)
                loaded.density = density
                scene = loaded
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
