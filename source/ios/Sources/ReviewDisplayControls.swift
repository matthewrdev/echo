import SwiftUI

struct ReviewDisplayControls: View {
    @Binding var options: ReviewDisplayOptions

    var body: some View {
        Menu {
            Picker("Surface", selection: $options.mode) {
                ForEach(ReviewModelMode.allCases) { Text($0.rawValue).tag($0) }
            }
            Toggle("Model", isOn: $options.modelVisible)
            Toggle("Preview points", isOn: $options.pointsVisible)
            Toggle("Cameras", isOn: $options.camerasVisible)
            ControlGroup("Point size") {
                Button("Smaller points") { options.pointSize = max(1, options.pointSize - 1) }
                Button("Larger points") { options.pointSize = min(12, options.pointSize + 1) }
            }
            Picker("Camera opacity", selection: $options.cameraOpacity) {
                Text("25%").tag(0.25)
                Text("50%").tag(0.5)
                Text("100%").tag(1.0)
            }
        } label: {
            Image(systemName: "square.3.layers.3d")
        }
        .accessibilityLabel("Display options")
    }
}
