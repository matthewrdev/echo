import EchoDensity
import EchoMobile
import SceneKit
import SwiftUI

struct ReviewViewport: View {
    let scene: SCNScene
    let onSelect: (String) -> Void
    var additionalControls: AnyView? = nil
    var profiler: ModelRenderingProfiler?
    var measurementMetric: Bool?
    @StateObject private var measurement = SurfaceDistance()
    var onMeasurePoint: ((SCNVector3) -> Void)?
    var onCropDrag: ((String, SCNVector3) -> Void)?
    @State private var snapshotRequest = 0
    @State private var snapshot: Image?
    @State private var display = ReviewDisplayOptions()
    @State private var angle = ReviewViewAngle.perspective
    @State private var zoom = 0
    @State private var reset = 0

    @State private var selectedFace: Int?
    @State private var heatmap: SCNGeometry?
    @State private var applied: TexelDensityScale?
    private var density: ReviewDensity? { (scene as? ReviewScene)?.density }
    private var scale: TexelDensityScale? {
        guard let density, display.mode == .density else { return nil }
        return display.automaticDensity ? .automatic(density.values.range) : .absolute
    }

    var body: some View {
        ReviewSceneView(
            scene: scene, angle: angle, zoom: zoom, reset: reset, onSelect: onSelect, profiler: profiler,
            display: display, snapshotRequest: snapshotRequest, onSnapshot: { snapshot = Image(uiImage: $0) },
            measurement: measurementMetric == nil ? nil : measurement, onMeasurePoint: onMeasurePoint,
            onCropDrag: onCropDrag, heatmap: heatmap, onFace: { selectedFace = $0 }
        )
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .accessibilityIdentifier("reconstruction-viewport")
        .onAppear {
            display.pointsVisible = scene.rootNode.childNode(withName: "review-artifact", recursively: false) == nil
            display.camerasVisible =
                scene.rootNode.childNode(withName: "review-cameras", recursively: false)?.isHidden == false
        }
        .task(id: scale) {
            guard let scale, let density else {
                applied = nil
                heatmap = nil
                return
            }
            guard let geometry = try? await density.geometry(scale: scale), !Task.isCancelled else { return }
            heatmap = geometry
            applied = scale
        }
        .overlay(alignment: .topLeading) {
            if let density, display.modelVisible, !measurement.awaitingEnd,
                display.mode == .textured || display.mode == .density
            {
                ReviewDensityOverlay(
                    density: density, scale: scale, unit: display.densityUnit,
                    selected: selectedFace, loading: scale != nil && applied != scale)
            }
        }
        .overlay(alignment: .bottomLeading) {
            if let measurementMetric {
                SurfaceDistanceBadge(measurement, metric: measurementMetric).padding(.trailing, 76)
            }
        }
        .onChange(of: display.modelVisible) { _, visible in
            if !visible { measurement.clear() }
        }
        .onDisappear { measurement.clear() }
        .overlay(alignment: .bottomTrailing) {
            ViewThatFits(in: .vertical) {
                controls.fixedSize(horizontal: false, vertical: true)
                ScrollView(.vertical, showsIndicators: false) { controls }
            }.frame(width: 58).padding()
        }
    }

    private var controls: some View {
        VStack(spacing: 12) {
            if let additionalControls { additionalControls }
            Menu {
                Button("Capture view") { snapshotRequest += 1 }
                if let snapshot {
                    ShareLink(item: snapshot, preview: SharePreview("Echo model", image: snapshot)) {
                        Label("Share captured image", systemImage: "square.and.arrow.up")
                    }
                }
            } label: {
                Image(systemName: "camera")
            }
            .accessibilityLabel("Share model image")
            ReviewDisplayControls(options: $display, density: density)
            Menu {
                Button("Reset view") { reset += 1 }
                Picker("View angle", selection: $angle) {
                    ForEach(ReviewViewAngle.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                }
            } label: {
                Image(systemName: "cube.transparent")
            }
            .accessibilityLabel("View angle")

        }
        .font(.title3).padding(14)
        .background(.regularMaterial, in: Capsule())
    }
}
