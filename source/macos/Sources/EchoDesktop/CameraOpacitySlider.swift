import SwiftUI

struct CameraOpacitySlider: View {
    @Binding var opacity: Double

    var body: some View {
        Slider(value: $opacity, in: 0...1, step: 0.05) {
            Text("Camera opacity")
        }
        .frame(width: 210)
        .controlSize(.small)
        .help("Fade camera positions and viewing directions")
    }
}
