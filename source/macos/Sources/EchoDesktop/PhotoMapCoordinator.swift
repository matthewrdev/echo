import EchoRendering
import MapKit

final class PhotoMapCoordinator: NSObject, MKMapViewDelegate {
    var selection: (String?) -> Void
    private let palette = CameraTiltPalette()
    private var identity = ""
    private var signature = ""
    private var colors: [ObjectIdentifier: NSColor] = [:]
    private var cameraIDs: [ObjectIdentifier: String] = [:]
    private var cameraOverlays: [String: [MKOverlay]] = [:]
    private var selectedPhotoID: String?
    private var highlightedIDs: Set<String> = []
    private var updating = false
    private var model: ModelMapOverlay?
    private var modelOpacity = 0.8
    var locationGesture: NSClickGestureRecognizer?
    var pickLocation: ((CLLocationCoordinate2D) -> Void)?
    private var probe: GeographicProbeAnnotation?
    private var probeCircle: MKCircle?
    private var probeSignature = ""
    private var gpsPolygons: [GpsPolygon] = []
    private var gpsDraft: GpsPolygon?
    private var gpsOverlays: [MKOverlay] = []
    private var gpsColors: [ObjectIdentifier: NSColor] = [:]
    private var focusIdentity: String?

    func updateFocus(map: MKMapView, vertices: [GpsPolygonVertex], identity: String) {
        guard focusIdentity != identity, let bounds = ProjectPolygonGeometry().mapRect(vertices) else { return }
        focusIdentity = identity
        map.setVisibleMapRect(bounds, animated: false)
    }

    func updateGpsPolygons(map: MKMapView, polygons: [GpsPolygon], draft: GpsPolygon?) {
        guard gpsPolygons != polygons || gpsDraft != draft else { return }
        gpsPolygons = polygons
        gpsDraft = draft
        map.removeOverlays(gpsOverlays)
        gpsOverlays.removeAll()
        gpsColors.removeAll()
        for polygon in polygons {
            addGpsOverlay(map: map, polygon: polygon, isDraft: false)
        }
        if let draft {
            addGpsOverlay(map: map, polygon: draft, isDraft: true)
        }
    }

    private func addGpsOverlay(map: MKMapView, polygon: GpsPolygon, isDraft: Bool) {
        let coordinates = polygon.vertices.map(\.coordinate)
        let color: NSColor = polygon.mode == .include ? .systemGreen : .systemRed
        if coordinates.count >= 3 {
            addGpsOverlay(MKPolygon(coordinates: coordinates, count: coordinates.count), color: color, map: map)
        } else if coordinates.count == 2 {
            addGpsOverlay(MKPolyline(coordinates: coordinates, count: coordinates.count), color: color, map: map)
        }

        if isDraft {
            for coordinate in coordinates {
                addGpsOverlay(MKCircle(center: coordinate, radius: 1), color: color, map: map)
            }
        }
    }

    private func addGpsOverlay(_ overlay: MKOverlay, color: NSColor, map: MKMapView) {
        gpsOverlays.append(overlay)
        gpsColors[ObjectIdentifier(overlay)] = color
        map.addOverlay(overlay, level: .aboveLabels)
    }

    @objc func pickTestLocation(_ gesture: NSClickGestureRecognizer) {
        guard let pickLocation, let map = gesture.view as? MKMapView else { return }
        pickLocation(map.convert(gesture.location(in: map), toCoordinateFrom: map))
    }

    func updateProbe(map: MKMapView, position: GeoPosition?, accuracy: Double) {
        let signature = position.map { "\($0.latitude):\($0.longitude):\(accuracy)" } ?? ""
        guard signature != probeSignature else { return }
        probeSignature = signature
        if let probe { map.removeAnnotation(probe) }
        if let probeCircle { map.removeOverlay(probeCircle) }
        probe = nil
        probeCircle = nil
        guard let position else { return }
        let annotation = GeographicProbeAnnotation(position: position, accuracy: accuracy)
        probe = annotation
        map.addAnnotation(annotation)
        if !map.visibleMapRect.contains(MKMapPoint(annotation.coordinate)) {
            map.setCenter(annotation.coordinate, animated: false)
        }
        if accuracy > 0 {
            let circle = MKCircle(center: annotation.coordinate, radius: accuracy)
            probeCircle = circle
            map.addOverlay(circle)
        }
    }

    init(selection: @escaping (String?) -> Void) { self.selection = selection }

    func updateModel(map: MKMapView, model: ModelMapOverlay?, opacity: Double) {
        if self.model !== model {
            if let previous = self.model { map.removeOverlay(previous) }
            self.model = model
            if let model {
                map.addOverlay(model, level: .aboveRoads)
                let rect = model.boundingMapRect
                map.setVisibleMapRect(rect.insetBy(dx: -rect.width * 0.2, dy: -rect.height * 0.2), animated: false)
            }
        }
        modelOpacity = opacity
        if let model { map.renderer(for: model)?.alpha = opacity }
    }

    func update(map: MKMapView, cameras: [MapCamera], identity: String, selected: String?, boxed: Set<String> = []) {
        let signature =
            cameras.map {
                "\($0.id):\($0.position.latitude):\($0.position.longitude):\($0.pitchDegrees ?? 0):\($0.corners.first?.latitude ?? 0)"
            }.joined()
        let selected = cameras.contains { $0.id == selected } ? selected : nil
        var highlighted = Set(cameras.lazy.map(\.id)).intersection(boxed)
        if let selected { highlighted.insert(selected) }
        let camerasChanged = self.signature != signature || self.identity != identity
        guard camerasChanged || selectedPhotoID != selected || highlightedIDs != highlighted else { return }
        let shouldFit = self.identity != identity
        let previousSelection = selectedPhotoID
        highlightedIDs = highlighted
        selectedPhotoID = selected
        self.identity = identity
        self.signature = signature
        updating = true
        defer { updating = false }
        if camerasChanged {
            rebuild(map: map, cameras: cameras, fit: shouldFit)
        } else if previousSelection != selected {
            for id in [previousSelection, selected].compactMap({ $0 }) {
                guard let camera = cameras.first(where: { $0.id == id }) else { continue }
                let overlays = cameraOverlays.removeValue(forKey: id) ?? []
                map.removeOverlays(overlays)
                for overlay in overlays {
                    colors.removeValue(forKey: ObjectIdentifier(overlay))
                    cameraIDs.removeValue(forKey: ObjectIdentifier(overlay))
                }
                addFrustum(camera, map: map)
            }
        }
        updateEmphasis(map: map)
    }

    private func rebuild(map: MKMapView, cameras: [MapCamera], fit: Bool) {
        map.removeAnnotations(map.annotations.filter { $0 is PhotoMapAnnotation })
        map.removeOverlays(cameraOverlays.values.flatMap { $0 })
        colors.removeAll()
        cameraIDs.removeAll()
        cameraOverlays.removeAll()
        var extent = model?.boundingMapRect ?? MKMapRect.null
        for overlay in gpsOverlays { extent = extent.union(overlay.boundingMapRect) }
        for camera in cameras {
            let annotation = PhotoMapAnnotation(camera: camera)
            map.addAnnotation(annotation)
            let origin = annotation.coordinate
            let location = MKMapPoint(origin)
            extent = extent.union(MKMapRect(x: location.x, y: location.y, width: 1, height: 1))
            if !camera.corners.isEmpty {
                let corners = camera.corners.map {
                    CLLocationCoordinate2D(latitude: $0.latitude, longitude: $0.longitude)
                }
                extent = extent.union(MKPolygon(coordinates: corners, count: corners.count).boundingMapRect)
            }
            addFrustum(camera, map: map)
        }
        if fit, !extent.isNull {
            let minimum = 40 / MKMetersPerMapPointAtLatitude(cameras.first?.position.latitude ?? 0)
            let padding = max(minimum, max(extent.width, extent.height) * 0.15)
            map.setVisibleMapRect(extent.insetBy(dx: -padding, dy: -padding), animated: false)
        }
    }

    private func addFrustum(_ camera: MapCamera, map: MKMapView) {
        let corners = camera.displayCorners(selected: camera.id == selectedPhotoID).map {
            CLLocationCoordinate2D(latitude: $0.latitude, longitude: $0.longitude)
        }
        guard !corners.isEmpty else { return }
        let origin = CLLocationCoordinate2D(latitude: camera.position.latitude, longitude: camera.position.longitude)
        let color = palette.color(pitch: camera.pitchDegrees)
        add(MKPolygon(coordinates: corners, count: corners.count), color: color, cameraID: camera.id, map: map)
        for corner in corners {
            let ray = MKPolyline(coordinates: [origin, corner], count: 2)
            add(ray, color: color.withAlphaComponent(0.6), cameraID: camera.id, map: map)
        }
    }

    private func add(_ overlay: MKOverlay, color: NSColor, cameraID: String, map: MKMapView) {
        colors[ObjectIdentifier(overlay)] = color
        cameraIDs[ObjectIdentifier(overlay)] = cameraID
        cameraOverlays[cameraID, default: []].append(overlay)
        map.addOverlay(overlay)
    }

    private func updateEmphasis(map: MKMapView) {
        for annotation in map.annotations {
            guard let annotation = annotation as? PhotoMapAnnotation else { continue }
            if let view = map.view(for: annotation) {
                applyEmphasis(to: view, cameraID: annotation.camera.id)
            }
            if annotation.camera.id == selectedPhotoID {
                map.selectAnnotation(annotation, animated: false)
            } else {
                map.deselectAnnotation(annotation, animated: false)
            }
        }
        for overlay in map.overlays {
            guard let renderer = map.renderer(for: overlay) as? MKOverlayPathRenderer,
                let cameraID = cameraIDs[ObjectIdentifier(overlay)]
            else { continue }
            renderer.alpha = opacity(for: cameraID)
            renderer.lineWidth = highlightedIDs.contains(cameraID) ? 3 : 1
            renderer.setNeedsDisplay()
        }
    }

    private func opacity(for cameraID: String) -> CGFloat {
        highlightedIDs.isEmpty || highlightedIDs.contains(cameraID) ? 1 : 0.18
    }

    private func applyEmphasis(to view: MKAnnotationView, cameraID: String) {
        view.alphaValue = opacity(for: cameraID)
        if let marker = view as? MKMarkerAnnotationView {
            let highlighted = selectedPhotoID == cameraID
            marker.titleVisibility = highlightedIDs.isEmpty ? .adaptive : highlighted ? .visible : .hidden
            marker.subtitleVisibility = highlighted ? .visible : .hidden
        }
    }

    func mapView(_ mapView: MKMapView, rendererFor overlay: MKOverlay) -> MKOverlayRenderer {
        if let color = gpsColors[ObjectIdentifier(overlay)] {
            let renderer: MKOverlayPathRenderer
            if let polygon = overlay as? MKPolygon {
                renderer = MKPolygonRenderer(polygon: polygon)
            } else if let circle = overlay as? MKCircle {
                renderer = MKCircleRenderer(circle: circle)
            } else if let line = overlay as? MKPolyline {
                renderer = MKPolylineRenderer(polyline: line)
            } else {
                return MKOverlayRenderer(overlay: overlay)
            }
            renderer.strokeColor = color
            renderer.fillColor = color.withAlphaComponent(0.22)
            renderer.lineWidth = 2.5
            return renderer
        }
        if let circle = overlay as? MKCircle, circle === probeCircle {
            let renderer = MKCircleRenderer(circle: circle)
            renderer.strokeColor = .systemPink
            renderer.fillColor = NSColor.systemPink.withAlphaComponent(0.12)
            renderer.lineWidth = 2
            return renderer
        }
        if let model = overlay as? ModelMapOverlay {
            let renderer = ModelMapOverlayRenderer(model: model)
            renderer.alpha = modelOpacity
            return renderer
        }
        let renderer: MKOverlayPathRenderer
        if let polygon = overlay as? MKPolygon {
            let polygonRenderer = MKPolygonRenderer(polygon: polygon)
            polygonRenderer.fillColor = colors[ObjectIdentifier(overlay)]?.withAlphaComponent(0.1)
            renderer = polygonRenderer
        } else if let line = overlay as? MKPolyline {
            renderer = MKPolylineRenderer(polyline: line)
        } else {
            return MKOverlayRenderer(overlay: overlay)
        }
        renderer.strokeColor = colors[ObjectIdentifier(overlay)]
        if let cameraID = cameraIDs[ObjectIdentifier(overlay)] {
            renderer.lineWidth = highlightedIDs.contains(cameraID) ? 3 : 1
            renderer.alpha = opacity(for: cameraID)
        }
        return renderer
    }

    func mapView(_ mapView: MKMapView, viewFor annotation: MKAnnotation) -> MKAnnotationView? {
        if annotation is GeographicProbeAnnotation {
            let marker = MKMarkerAnnotationView(annotation: annotation, reuseIdentifier: nil)
            marker.markerTintColor = .systemPink
            marker.glyphImage = NSImage(systemSymbolName: "location.fill", accessibilityDescription: "Test location")
            marker.canShowCallout = true
            marker.displayPriority = .required
            return marker
        }
        guard let annotation = annotation as? PhotoMapAnnotation else { return nil }
        let view = MKMarkerAnnotationView(annotation: annotation, reuseIdentifier: nil)
        view.markerTintColor = palette.color(pitch: annotation.camera.pitchDegrees)
        view.glyphImage = NSImage(systemSymbolName: "camera.fill", accessibilityDescription: "Camera")
        view.canShowCallout = true
        view.displayPriority = .required
        applyEmphasis(to: view, cameraID: annotation.camera.id)
        return view
    }

    func mapView(_ mapView: MKMapView, didSelect view: MKAnnotationView) {
        guard !updating, let annotation = view.annotation as? PhotoMapAnnotation else { return }
        selection(annotation.camera.id)
    }

    func mapView(_ mapView: MKMapView, didDeselect view: MKAnnotationView) {
        guard !updating, let annotation = view.annotation as? PhotoMapAnnotation else { return }
        // MapKit deselects the previous marker before selecting another one.
        // Only clear selection once that transition has settled on empty space.
        DispatchQueue.main.async { [weak self, weak mapView] in
            guard let self, let mapView, mapView.selectedAnnotations.isEmpty,
                self.selectedPhotoID == annotation.camera.id
            else { return }
            self.selection(nil)
        }
    }
}
