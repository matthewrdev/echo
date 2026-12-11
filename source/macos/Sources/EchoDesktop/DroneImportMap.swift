import EchoDrone
import EchoMaps
import SwiftUI

struct DroneImportMap: View {
    let photos: [DroneImportPhoto]
    let appearances: [URL: DroneMapAppearance]
    @Binding var selection: Set<URL>

    var body: some View {
        MapboxMap(scene: MapScene(identity: "drone-import", markers: markers, boxSelection: true)) { event in
            if event.kind == "select" || event.kind == "box" {
                let ids = Set(event.ids ?? [])
                selection = Set(photos.filter { ids.contains($0.id.absoluteString) }.map(\.id))
            }
        }
    }

    private var markers: [MapMarker] {
        photos.compactMap { photo in
            guard let coordinate = photo.coordinate else { return nil }
            let appearance = appearances[photo.id]
            return MapMarker(
                id: photo.id.absoluteString,
                coordinate: MapCoordinate(latitude: coordinate.latitude, longitude: coordinate.longitude),
                color: MapColor().hex(Color(nsColor: appearance?.color ?? .systemGray)),
                selected: appearance?.selected == true, opacity: appearance?.excluded == true ? 0.38 : 1)
        }
    }
}
