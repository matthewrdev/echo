import EchoMaps
import EchoMobile
import EchoRendering
import MapKit
import SwiftUI

struct NativePhotoMap: View {
    let cameras: [MapCamera]
    let identity: String
    let satellite: Bool
    @Binding var selected: String?
    var boxed: Set<String> = []
    var boxSelection: ((Set<String>) -> Void)? = nil
    var singleSelection: ((String?) -> Void)? = nil
    var modelOverlay: ModelMapOverlay? = nil
    var modelOpacity = 0.8
    var testLocation: GeoPosition? = nil
    var testAccuracy = 0.0
    var pickLocation: ((CLLocationCoordinate2D) -> Void)? = nil
    var gpsPolygons: [GpsPolygon] = []
    var gpsDraft: GpsPolygon? = nil
    var focusVertices: [GpsPolygonVertex] = []
    var plannedTrack: PlannedTrack? = nil
    var focusIdentity = ""
    var regionShapes: [MapShape] = []
    var regionImage: MapImageOverlay?
    var includedIDs: Set<String>?
    var showCameras = true
    var showFrustums = true
    var cameraOpacity = 1.0
    var controlBottomInset: Double?

    var body: some View {
        MapboxMap(scene: scene) { event in
            switch event.kind {
            case "pick":
                if let location = event.coordinate {
                    pickLocation?(CLLocationCoordinate2D(latitude: location.latitude, longitude: location.longitude))
                }
            case "select": (singleSelection ?? { selected = $0 })(event.ids?.first)
            case "box": boxSelection?(Set(event.ids ?? []))
            default: break
            }
        }
    }

    var scene: MapScene {
        let palette = CameraTiltPalette()
        var markers: [EchoMaps.MapMarker] = []
        var shapes = regionShapes + (plannedTrack?.shapes ?? [])
        for camera in cameras {
            let active = camera.id == selected || boxed.contains(camera.id)
            let color =
                includedIDs.map { $0.contains(camera.id) ? "#26d6aa" : "#ff625a" }
                ?? MapColor().hex(Color(nsColor: palette.color(pitch: camera.pitchDegrees)))
            let position = coordinate(camera.position)
            if showCameras {
                markers.append(
                    EchoMaps.MapMarker(
                        id: camera.id, coordinate: position, color: color, selected: active, opacity: cameraOpacity))
            }
            guard showFrustums else { continue }
            let corners = camera.displayCorners(selected: active).map(coordinate)
            if !corners.isEmpty {
                shapes.append(
                    MapShape(
                        coordinates: corners, color: color, opacity: cameraOpacity * (active ? 0.22 : 0.07),
                        lineOpacity: cameraOpacity))
                for corner in corners {
                    shapes.append(
                        MapShape(
                            coordinates: [position, corner], color: color, closed: false, lineOpacity: cameraOpacity))
                }
            }
        }
        for polygon in gpsPolygons + (gpsDraft.map { [$0] } ?? []) {
            let points = polygon.vertices.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
            let color = polygon.mode == .include ? "#30b050" : "#ff453a"
            shapes.append(MapShape(coordinates: points, color: color))
            if polygon.id == gpsDraft?.id {
                for (index, point) in points.enumerated() {
                    markers.append(EchoMaps.MapMarker(id: "polygon-\(index)", coordinate: point, color: color))
                }
            }
        }
        if let testLocation {
            let center = coordinate(testLocation)
            markers.append(EchoMaps.MapMarker(id: "probe", coordinate: center, color: "#ff9500"))
            if testAccuracy > 0 { shapes.append(MapShape(coordinates: center.circle(radius: testAccuracy))) }
        }
        return MapScene(
            identity: identity + focusIdentity, style: satellite ? "satellite-v9" : "streets-v12",
            markers: markers, shapes: shapes,
            focus: focusVertices.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) },
            image: regionImage ?? imageOverlay, picking: pickLocation != nil, boxSelection: boxSelection != nil,
            controlBottomInset: controlBottomInset ?? (includedIDs == nil ? 180 : 16))
    }

    private func coordinate(_ value: GeoPosition) -> MapCoordinate {
        MapCoordinate(latitude: value.latitude, longitude: value.longitude)
    }

    private var imageOverlay: MapImageOverlay? {
        guard let modelOverlay, let tiff = modelOverlay.image.tiffRepresentation,
            let bitmap = NSBitmapImageRep(data: tiff), let png = bitmap.representation(using: .png, properties: [:])
        else { return nil }
        let rect = modelOverlay.boundingMapRect
        let corners = [
            MKMapPoint(x: rect.minX, y: rect.minY), MKMapPoint(x: rect.maxX, y: rect.minY),
            MKMapPoint(x: rect.maxX, y: rect.maxY), MKMapPoint(x: rect.minX, y: rect.maxY),
        ]
        .map { MapCoordinate(latitude: $0.coordinate.latitude, longitude: $0.coordinate.longitude) }
        return MapImageOverlay(
            dataURL: "data:image/png;base64," + png.base64EncodedString(), corners: corners, opacity: modelOpacity)
    }
}
