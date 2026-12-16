import EchoMaps
import EchoMobile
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
    private var onArea: (CaptureAreaLabel) -> Void = { _ in }
    private var labels: [CaptureAreaLabel] = []
    private var annotations: [ViewAnnotation] = []
    private var canCenterOnLocation = false

    func attach(_ view: MapView, showsLocation: Bool) {
        self.view = view
        polygons = view.annotations.makePolygonAnnotationManager()
        lines = view.annotations.makePolylineAnnotationManager()
        circles = view.annotations.makeCircleAnnotationManager()
        subscriptions.append(view.mapboxMap.onMapLoaded.observe { [weak self] _ in self?.fit() })
        subscriptions.append(view.gestures.onMapTap.observe { [weak self] _ in self?.onSelect(nil) })
        if showsLocation {
            view.location.options.puckBearing = .heading
            view.location.options.puckBearingEnabled = true
            view.location.options.puckType = .puck2D(.makeDefault(showBearing: true))
            canCenterOnLocation = true
            subscriptions.append(
                view.mapboxMap.onCameraChanged.observe { [weak self] _ in
                    if self?.view?.mapboxMap.isGestureInProgress == true { self?.canCenterOnLocation = false }
                })
            subscriptions.append(
                view.location.onLocationChange.observe { [weak self] _ in
                    if self?.canCenterOnLocation == true { self?.fit() }
                })
        }
    }

    private func updateLabels(_ next: [CaptureAreaLabel], in view: MapView) {
        guard labels != next else { return }
        labels = next
        for annotation in annotations { annotation.remove() }
        annotations = next.map { label in
            var style = UIButton.Configuration.filled()
            style.title = label.name
            style.baseBackgroundColor = UIColor.black.withAlphaComponent(0.72)
            style.baseForegroundColor = .white
            style.cornerStyle = .capsule
            // Keep a finger-sized target while drawing only a compact caption.
            style.contentInsets = NSDirectionalEdgeInsets(top: 15, leading: 6, bottom: 15, trailing: 6)
            style.background.backgroundInsets = NSDirectionalEdgeInsets(top: 13, leading: 0, bottom: 13, trailing: 0)
            style.titleTextAttributesTransformer = UIConfigurationTextAttributesTransformer { input in
                var attributes = input
                attributes.font = UIFont.preferredFont(forTextStyle: .caption2)
                return attributes
            }
            let button = UIButton(configuration: style)
            button.addAction(UIAction { [weak self] _ in self?.onArea(label) }, for: .primaryActionTriggered)
            button.accessibilityIdentifier = "map-area-" + label.id
            button.sizeToFit()
            let annotation = ViewAnnotation(coordinate: coordinate(label.coordinate), view: button)
            annotation.allowOverlap = false
            annotation.allowOverlapWithPuck = false
            view.viewAnnotations.add(annotation)
            return annotation
        }
    }

    func update(
        scene: MapScene, labels: [CaptureAreaLabel], onArea: @escaping (CaptureAreaLabel) -> Void,
        onSelect: @escaping (String?) -> Void
    ) {
        guard let view else { return }
        if self.scene?.style != scene.style {
            view.mapboxMap.styleURI = StyleURI(rawValue: "mapbox://styles/mapbox/" + scene.style)
        }
        self.scene = scene
        self.onSelect = onSelect
        self.onArea = onArea
        updateLabels(labels, in: view)
        circles?.annotations = scene.markers.map { marker in
            var point = CircleAnnotation(id: marker.id, centerCoordinate: coordinate(marker.coordinate))
            point.circleRadius = marker.selected ? 7 : 5
            point.circleColor = StyleColor(rawValue: marker.color)
            point.circleOpacity = marker.opacity
            point.circleStrokeWidth = marker.selected ? 2 : 1
            point.circleStrokeColor = StyleColor(.white)
            point.tapHandler = { [weak self] _ in
                guard let self else { return false }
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
        if points.isEmpty {
            guard canCenterOnLocation, let location = view.location.latestLocation else { return }
            canCenterOnLocation = false
            fittedIdentity = scene.identity
            view.mapboxMap.setCamera(to: CameraOptions(center: location.coordinate, zoom: 15))
            return
        }
        canCenterOnLocation = false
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
