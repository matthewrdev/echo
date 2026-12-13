import EchoMaps
import MapboxMaps
import SwiftUI

struct OfflineFieldMapCanvas: UIViewRepresentable {
    let scene: MapScene
    var onSelect: (String?) -> Void = { _ in }
    var onPick: (MapCoordinate) -> Void = { _ in }

    func makeCoordinator() -> FieldMapCoordinator { FieldMapCoordinator() }

    func makeUIView(context: Context) -> MapView {
        let view = MapView(
            frame: .zero,
            mapInitOptions: MapInitOptions(
                styleURI: StyleURI(rawValue: "mapbox://styles/mapbox/" + scene.style)))
        view.ornaments.options.compass.visibility = .hidden
        context.coordinator.attach(view)
        return view
    }

    func updateUIView(_ view: MapView, context: Context) {
        context.coordinator.update(scene: scene, onSelect: onSelect, onPick: onPick)
    }
}
