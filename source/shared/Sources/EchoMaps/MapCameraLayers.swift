import SwiftUI

public struct MapCameraLayers: View {
    private let count: Int
    @Binding private var cameras: Bool
    @Binding private var frustums: Bool
    private let distance: Binding<Double>?

    public init(count: Int, cameras: Binding<Bool>, frustums: Binding<Bool>, distance: Binding<Double>? = nil) {
        self.count = count
        _cameras = cameras
        _frustums = frustums
        self.distance = distance
    }

    public var body: some View {
        MapLayerToggle(
            "Camera positions", symbol: "camera.fill", detail: "\(count.formatted()) located",
            isOn: $cameras
        ).accessibilityIdentifier("map-camera-positions")
        MapLayerToggle("Camera frustums", symbol: "viewfinder", isOn: $frustums)
            .accessibilityIdentifier("map-frustum-settings")
        if frustums, let distance {
            HStack {
                Slider(value: distance, in: 1...100).accessibilityLabel("Frustum distance")
                Text("\(Int(distance.wrappedValue.rounded())) m").monospacedDigit().font(.callout)
            }.padding(.horizontal, 12).padding(.bottom, 6)
        }
    }
}
