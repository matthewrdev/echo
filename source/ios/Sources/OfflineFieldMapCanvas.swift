import EchoMaps
import MapboxMaps
import SwiftUI

struct OfflineFieldMapCanvas: UIViewRepresentable {
    let scene: MapScene

    func makeUIView(context: Context) -> MapView {
        let coordinates = scene.markers.map(\.coordinate) + scene.shapes.flatMap(\.coordinates)
        let first = coordinates.first ?? MapCoordinate(latitude: 0, longitude: 0)
        let centre = CLLocationCoordinate2D(latitude: first.latitude, longitude: first.longitude)
        let view = MapView(
            frame: .zero,
            mapInitOptions: MapInitOptions(cameraOptions: CameraOptions(center: centre, zoom: 15), styleURI: .outdoors))
        let markers = view.annotations.makeCircleAnnotationManager()
        markers.annotations = scene.markers.map {
            var point = CircleAnnotation(
                id: $0.id,
                centerCoordinate: CLLocationCoordinate2D(
                    latitude: $0.coordinate.latitude, longitude: $0.coordinate.longitude))
            point.circleRadius = 5
            point.circleColor = StyleColor(.systemBlue)
            point.circleStrokeWidth = 1
            point.circleStrokeColor = StyleColor(.white)
            return point
        }
        let outlines = view.annotations.makePolylineAnnotationManager()
        outlines.annotations = scene.shapes.filter { $0.coordinates.count >= 2 }.map { shape in
            var coordinates = shape.coordinates.map {
                CLLocationCoordinate2D(latitude: $0.latitude, longitude: $0.longitude)
            }
            if shape.closed, let first = coordinates.first { coordinates.append(first) }
            var line = PolylineAnnotation(lineCoordinates: coordinates)
            line.lineColor = StyleColor(.systemOrange)
            line.lineWidth = 2
            return line
        }
        return view
    }

    func updateUIView(_ uiView: MapView, context: Context) {}
}
