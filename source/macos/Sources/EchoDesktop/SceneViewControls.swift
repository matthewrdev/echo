import SwiftUI

struct SceneViewControls: View {
    @ObservedObject var controller: SceneViewportController
    @Binding var showGround: Bool
    @Binding var showBackFaces: Bool
    let metricScale: Bool

    var body: some View {
        VStack(spacing: 4) {
            Button("Reset view", systemImage: "arrow.counterclockwise") { controller.reset() }
                .help("Fit the cloud or mesh with world up vertical")
            Button("Show back faces", systemImage: "square.3.layers.3d") { showBackFaces.toggle() }
                .labelStyle(ViewerIconLabelStyle(selected: showBackFaces))
                .accessibilityValue(showBackFaces ? "On" : "Off")
                .help("Show or hide the back of mesh faces")
            Button("Ground grid", systemImage: "grid") { showGround.toggle() }
                .labelStyle(ViewerIconLabelStyle(selected: showGround))
                .accessibilityValue(showGround ? "On" : "Off")
                .help(
                    metricScale
                        ? "Ground grid: 1 m cells, 10 m guides" : "Ground grid: 1 unit cells; metric scale unavailable")
        }.labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain).fixedSize()
    }
}
