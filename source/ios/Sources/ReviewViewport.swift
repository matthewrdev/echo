import SceneKit
import SwiftUI

struct ReviewViewport: View {
    let scene: SCNScene
    let onSelect: (String) -> Void
    var profiler: ModelRenderingProfiler?
    var onMeasurePoint: ((SCNVector3) -> Void)?
    var onCropDrag: ((String, SCNVector3) -> Void)?
    @State private var snapshotRequest = 0
    @State private var snapshot: Image?
    @State private var display = ReviewDisplayOptions()
    @State private var angle = ReviewViewAngle.perspective
    @State private var zoom = 0
    @State private var reset = 0

    var body: some View {
        ReviewSceneView(
            scene: scene, angle: angle, zoom: zoom, reset: reset, onSelect: onSelect, profiler: profiler,
            display: display, snapshotRequest: snapshotRequest, onSnapshot: { snapshot = Image(uiImage: $0) },
            onMeasurePoint: onMeasurePoint, onCropDrag: onCropDrag
        )
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .accessibilityIdentifier("reconstruction-viewport")
        .onAppear {
            display.pointsVisible = scene.rootNode.childNode(withName: "review-artifact", recursively: false) == nil
            display.camerasVisible =
                scene.rootNode.childNode(withName: "review-cameras", recursively: false)?.isHidden == false
        }
        .overlay(alignment: .bottomTrailing) {
            HStack(spacing: 12) {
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
                ReviewDisplayControls(options: $display)
                Menu {
                    Picker("View angle", selection: $angle) {
                        ForEach(ReviewViewAngle.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                    }
                } label: {
                    Image(systemName: "cube.transparent")
                }
                .accessibilityLabel("View angle")
                Button {
                    zoom -= 1
                } label: {
                    Image(systemName: "minus.magnifyingglass")
                }
                .accessibilityLabel("Zoom out")
                Button {
                    zoom += 1
                } label: {
                    Image(systemName: "plus.magnifyingglass")
                }
                .accessibilityLabel("Zoom in")
                Button {
                    reset += 1
                } label: {
                    Image(systemName: "arrow.up.left.and.arrow.down.right")
                }
                .accessibilityLabel("Fit reconstruction")
            }
            .font(.title3).padding(14).background(.regularMaterial, in: Capsule()).padding()
        }
    }
}
