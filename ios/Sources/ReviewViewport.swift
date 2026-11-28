import SceneKit
import SwiftUI

struct ReviewViewport: View {
    let scene: SCNScene
    let onSelect: (String) -> Void
    var profiler: ModelRenderingProfiler?
    @State private var angle = ReviewViewAngle.perspective
    @State private var zoom = 0
    @State private var reset = 0

    var body: some View {
        ReviewSceneView(scene: scene, angle: angle, zoom: zoom, reset: reset, onSelect: onSelect, profiler: profiler)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .accessibilityIdentifier("reconstruction-viewport")
            .overlay(alignment: .bottomTrailing) {
                HStack(spacing: 12) {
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
