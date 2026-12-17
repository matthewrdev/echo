import SceneKit
import SwiftUI

public struct CoverageEvidenceView: View {
    private let review: DesktopReview
    private let loadSurface: (@Sendable () throws -> MobileMesh)?
    private let viewport: ((SCNScene, AnyView) -> AnyView)?
    @State private var metric = CoverageMetric.density
    @State private var surface = false
    @State private var weakOnly = false
    @State private var scene: SCNScene?
    @State private var renderedSurface = false
    @State private var counts: [Int] = []
    @State private var error: String?
    @State private var loading = false

    public init(
        review: DesktopReview, modelURL: URL? = nil, loadSurface: (@Sendable () throws -> MobileMesh)? = nil,
        viewport: ((SCNScene, AnyView) -> AnyView)? = nil
    ) {
        self.review = review
        if let loadSurface {
            self.loadSurface = loadSurface
        } else if let modelURL {
            self.loadSurface = { try MobileMeshReader().read(modelURL) }
        } else {
            self.loadSurface = nil
        }
        self.viewport = viewport
    }

    public var body: some View {
        VStack(spacing: 10) {
            if let scene {
                Group {
                    if let viewport {
                        viewport(scene, AnyView(controls))
                    } else {
                        SceneView(
                            scene: scene,
                            pointOfView: scene.rootNode.childNode(withName: "review-camera", recursively: false),
                            options: [.allowsCameraControl, .autoenablesDefaultLighting]
                        )
                        .overlay(alignment: .bottomTrailing) {
                            controls.padding().background(.regularMaterial, in: RoundedRectangle(cornerRadius: 16))
                                .padding()
                        }
                    }
                }.accessibilityIdentifier("coverage-evidence-scene")
                    .overlay { if loading { ProgressView("Calculating coverage…") } }
            } else if loading {
                ProgressView("Calculating coverage…").frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            if let error {
                Text(error).foregroundStyle(.secondary).padding()
                if surface { Button("Return to points") { surface = false } }
            }
            if counts.count == 4 {
                Text(metric.explanation).font(.caption.weight(.semibold))
                HStack {
                    Text(renderedSurface ? "Triangles" : "Points")
                    legend("Unknown", .gray, counts[0])
                    legend("Low", .red, counts[1])
                    legend("Medium", .orange, counts[2])
                    legend("High", .green, counts[3])
                }
                .font(.caption).accessibilityIdentifier("coverage-evidence-counts")
            }
            DisclosureGroup("About coverage") {
                Text(
                    surface
                        ? "Each triangle is coloured from a nearby sample in 3D. Gray means unknown. Missing geometry cannot be scored."
                        : "Showing \(review.points.count) saved samples. Missing geometry cannot be scored."
                )
                .font(.caption).foregroundStyle(.secondary)
            }
        }.padding(10)
            .onChange(of: weakOnly) { _, _ in applyFilter() }
            .task(id: metric.rawValue + String(surface)) {
                loading = true
                counts = []
                error = nil
                let review = review
                let metric = metric
                let load = surface ? loadSurface : nil
                do {
                    let work = Task.detached(priority: .userInitiated) {
                        let evidence = try CoverageEvidence(review: review, metric: metric)
                        let mesh = try load?()
                        let bands = try mesh.map { try evidence.surfaceBands(mesh: $0) } ?? evidence.bands
                        return CoverageSceneData(evidence: evidence, mesh: mesh, bands: bands)
                    }
                    let result = try await withTaskCancellationHandler {
                        try await work.value
                    } onCancel: {
                        work.cancel()
                    }
                    try Task.checkCancellation()
                    scene = CoverageSceneBuilder.make(result)
                    renderedSurface = result.mesh != nil
                    counts = (0..<4).map { band in result.bands.filter { $0 == band }.count }
                    applyFilter()
                    loading = false
                } catch is CancellationError {} catch {
                    self.error = error.localizedDescription
                    scene = nil
                    counts = []
                    loading = false
                }
            }
    }

    private func legend(_ label: String, _ colour: Color, _ count: Int) -> some View {
        HStack(spacing: 4) {
            Circle().fill(colour).frame(width: 8, height: 8)
            Text("\(label) \(count)")
        }
    }

    private var availableMetrics: [CoverageMetric] {
        CoverageMetric.allCases.filter { option in
            switch option {
            case .density: return true
            case .confidence: return review.pointConfidence != nil
            case .resolution:
                return review.georeferenced && !review.frame.contains("arbitrary") && review.pointPhotos != nil
                    && review.cameras.contains { ($0.focalPixels ?? 0) > 0 }
            case .photoCount, .localPhotos, .viewingAngle: return review.pointPhotos != nil
            }
        }
    }

    private var controls: some View {
        Menu {
            Picker("Coverage metric", selection: $metric) {
                ForEach(availableMetrics) { Text($0.rawValue).tag($0) }
            }
            if loadSurface != nil {
                Toggle("On mesh", isOn: $surface).accessibilityIdentifier("coverage-surface")
            }
            Toggle("Highlight weak areas", isOn: $weakOnly)
        } label: {
            Label(metric.rawValue, systemImage: "slider.horizontal.3")
        }
    }

    private func applyFilter() {
        scene?.rootNode.childNode(withName: "coverage-band-3", recursively: false)?.opacity = weakOnly ? 0.08 : 1
    }
}
