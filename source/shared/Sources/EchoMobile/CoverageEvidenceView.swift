import SceneKit
import SwiftUI

public struct CoverageEvidenceView: View {
    private let review: DesktopReview
    private let modelURL: URL?
    private let viewport: ((SCNScene, AnyView) -> AnyView)?
    @State private var metric = CoverageMetric.density
    @State private var surface = false
    @State private var weakOnly = false
    @State private var scene: SCNScene?
    @State private var renderedSurface = false
    @State private var counts: [Int] = []
    @State private var error: String?
    @State private var loading = false

    public init(review: DesktopReview, modelURL: URL? = nil, viewport: ((SCNScene, AnyView) -> AnyView)? = nil) {
        self.review = review
        self.modelURL = modelURL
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
            if let error { Text(error).foregroundStyle(.secondary).padding() }
            if counts.count == 4 {
                Text(metric.rawValue).font(.caption.weight(.semibold))
                Text(
                    "\(renderedSurface ? "Triangles" : "Points"): unknown \(counts[0]) · Low \(counts[1]) · Medium \(counts[2]) · High \(counts[3])"
                )
                .font(.caption).accessibilityIdentifier("coverage-evidence-counts")
            }
            DisclosureGroup("About coverage") {
                Text(metric.explanation).font(.caption).foregroundStyle(.secondary)
                Text(
                    surface
                        ? "Surface colours use nearby saved-point evidence in 3D cells. Gray means no nearby evidence, not a confirmed hole."
                        : "Showing \(review.points.count) saved samples. Gray: unknown · red: low · orange: medium · green: high. Missing geometry cannot be scored."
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
                let url = surface ? modelURL : nil
                do {
                    let work = Task.detached(priority: .userInitiated) {
                        let evidence = try CoverageEvidence(review: review, metric: metric)
                        let mesh = try url.map { try MobileMeshReader().read($0) }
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

    private var controls: some View {
        Menu {
            Picker("Coverage metric", selection: $metric) {
                ForEach(CoverageMetric.allCases) { Text($0.rawValue).tag($0) }
            }
            if modelURL != nil {
                Toggle("On mesh", isOn: $surface).accessibilityIdentifier("coverage-surface")
            }
            Toggle("Highlight weak areas", isOn: $weakOnly)
        } label: {
            Label("Coverage options", systemImage: "slider.horizontal.3").labelStyle(.iconOnly)
        }
    }

    private func applyFilter() {
        scene?.rootNode.childNode(withName: "coverage-band-3", recursively: false)?.opacity = weakOnly ? 0.08 : 1
    }
}
