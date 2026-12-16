import EchoMaps
import MapboxMaps
import UIKit

final class FieldMapCoordinator {
    private weak var view: MapView?
    private var circles: CircleAnnotationManager?
    private var lines: PolylineAnnotationManager?
    private var polygons: PolygonAnnotationManager?
    private var subscriptions: [AnyCancelable] = []
    private var scene: MapScene?
    private var fittedIdentity = ""
    private var onSelect: (String?) -> Void = { _ in }
    private var onPick: (MapCoordinate) -> Void = { _ in }

    func attach(_ view: MapView) {
        self.view = view
        polygons = view.annotations.makePolygonAnnotationManager()
        lines = view.annotations.makePolylineAnnotationManager()
        circles = view.annotations.makeCircleAnnotationManager()
        subscriptions.append(view.mapboxMap.onMapLoaded.observe { [weak self] _ in self?.fit() })
        subscriptions.append(
            view.gestures.onMapTap.observe { [weak self] context in
                guard let self else { return }
                if self.scene?.picking == true {
                    self.onPick(
                        MapCoordinate(latitude: context.coordinate.latitude, longitude: context.coordinate.longitude))
                } else {
                    self.onSelect(nil)
                }
            })
    }

    func update(scene: MapScene, onSelect: @escaping (String?) -> Void, onPick: @escaping (MapCoordinate) -> Void) {
        guard let view else { return }
        if self.scene?.style != scene.style {
            view.mapboxMap.styleURI = StyleURI(rawValue: "mapbox://styles/mapbox/" + scene.style)
        }
        self.scene = scene
        self.onSelect = onSelect
        self.onPick = onPick
        circles?.annotations = scene.markers.map { marker in
            var point = CircleAnnotation(id: marker.id, centerCoordinate: coordinate(marker.coordinate))
            point.circleRadius = marker.selected ? 7 : 5
            point.circleColor = StyleColor(rawValue: marker.color)
            point.circleOpacity = marker.opacity
            point.circleStrokeWidth = marker.selected ? 2 : 1
            point.circleStrokeColor = StyleColor(.white)
            point.tapHandler = { [weak self] _ in
                guard let self, self.scene?.picking != true else { return false }
                self.onSelect(marker.id)
                return true
            }
            return point
        }
        lines?.annotations = scene.shapes.filter { $0.coordinates.count >= 2 }.map { shape in
            var points = shape.coordinates.map(coordinate)
            if shape.closed, let first = points.first { points.append(first) }
            var line = PolylineAnnotation(lineCoordinates: points)
            line.lineColor = StyleColor(rawValue: shape.color)
            line.lineWidth = shape.lineWidth ?? 1.5
            return line
        }
        polygons?.annotations = scene.shapes.filter { $0.closed && $0.coordinates.count >= 3 }.map { shape in
            var points = shape.coordinates.map(coordinate)
            points.append(points[0])
            var polygon = PolygonAnnotation(polygon: Polygon([points]))
            polygon.fillColor = StyleColor(rawValue: shape.color)
            polygon.fillOpacity = shape.opacity
            return polygon
        }
        fit()
    }

    private func fit() {
        guard let view, let scene, fittedIdentity != scene.identity,
            view.bounds.width > 0, view.bounds.height > 0
        else { return }
        let points =
            (scene.focus.isEmpty
            ? scene.markers.map(\.coordinate) + scene.shapes.flatMap(\.coordinates) : scene.focus).map(coordinate)
        guard !points.isEmpty else { return }
        let padding =
            scene.interactive
            ? UIEdgeInsets(top: 40, left: 40, bottom: 50, right: 110)
            : UIEdgeInsets(top: 6, left: 6, bottom: 6, right: 6)
        var camera = view.mapboxMap.camera(
            for: points, padding: padding, bearing: 0, pitch: 0)
        camera.zoom = min(camera.zoom ?? scene.fitMaxZoom, scene.fitMaxZoom)
        view.mapboxMap.setCamera(to: camera)
        fittedIdentity = scene.identity
    }

    private func coordinate(_ value: MapCoordinate) -> CLLocationCoordinate2D {
        CLLocationCoordinate2D(latitude: value.latitude, longitude: value.longitude)
    }
}
