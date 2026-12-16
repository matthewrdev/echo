import EchoMaps
import EchoMobile
import MapboxMaps
import SwiftUI

struct OfflineFieldMapCanvas: UIViewRepresentable {
    let scene: MapScene
    var showsLocation = false
    var labels: [CaptureAreaLabel] = []
    var onArea: (CaptureAreaLabel) -> Void = { _ in }
    var onSelect: (String?) -> Void = { _ in }

    func makeCoordinator() -> FieldMapCoordinator { FieldMapCoordinator() }

    func makeUIView(context: Context) -> MapView {
        let view = MapView(
            frame: .zero,
            mapInitOptions: MapInitOptions(
                styleURI: StyleURI(rawValue: "mapbox://styles/mapbox/" + scene.style)))
        view.ornaments.options.compass.visibility = .hidden
        context.coordinator.attach(view, showsLocation: showsLocation)
        return view
    }

    func updateUIView(_ view: MapView, context: Context) {
        context.coordinator.update(scene: scene, labels: labels, onArea: onArea, onSelect: onSelect)
    }
}
