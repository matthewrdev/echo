import CoreLocation
import EchoMaps
import EchoMobile
import SwiftUI

struct CaptureMiniMap<Handle: View>: View {
    @ObservedObject var location: CaptureLocationService
    let photos: [URL]
    let plannedTrack: PlannedTrack?
    let terrain: CaptureTerrain?
    @EnvironmentObject private var offlineMaps: OfflineFieldMapModel
    @EnvironmentObject private var mapSettings: MapboxSettings
    let hide: () -> Void
    @ViewBuilder let handle: () -> Handle
    @AppStorage("echo.mobile.mapStyle") private var mapStyle = MobileMapStyle.terrain
    @State private var located: [LocatedPhoto] = []
    @State private var loaded: Set<URL> = []
    @State private var current: PhotoLocation?
    @State private var fitIdentity = UUID().uuidString
    @State private var center: CLLocationCoordinate2D?
    @State private var radius = 60.0

    private var nearby: [LocatedPhoto] {
        guard let center else { return located }
        let origin = CLLocation(latitude: center.latitude, longitude: center.longitude)
        return located.filter {
            origin.distance(from: CLLocation(latitude: $0.location.latitude, longitude: $0.location.longitude)) < radius
                * 2
        }
    }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 4) {
                handle()
                Button(action: hide) { Image(systemName: "xmark").frame(width: 34, height: 34) }
                    .accessibilityLabel("Hide capture map").accessibilityIdentifier("hide-capture-mini-map")
            }.font(.caption).padding(.leading, 9)
            Group {
                if plannedTrack != nil && offlineMaps.ready {
                    OfflineFieldMapCanvas(scene: mapScene).allowsHitTesting(false)
                } else {
                    MapboxMap(scene: mapScene)
                }
            }
            .overlay(alignment: .topTrailing) {
                if let plannedTrack, let current {
                    let point = FlightCoordinate(latitude: current.latitude, longitude: current.longitude)
                    Text("~\(Int(plannedTrack.distance(from: point).rounded())) m to track")
                        .font(.caption2.bold()).padding(3).background(.regularMaterial)
                }
            }
            .overlay(alignment: .bottomLeading) {
                if let terrain, let current {
                    let height = terrain.elevation(latitude: current.latitude, longitude: current.longitude)
                    Text(
                        height.map {
                            "DEM " + $0.formatted(.number.precision(.fractionLength(0))) + " m · "
                                + terrain.verticalDatum
                        } ?? "No DEM sample"
                    )
                    .font(.caption2.bold()).lineLimit(1).minimumScaleFactor(0.7).padding(3).background(.regularMaterial)
                }
            }
            .overlay(alignment: .topLeading) {
                Text("N ↑").font(.caption2.bold()).padding(3).background(.regularMaterial)
            }
            HStack(spacing: 3) {
                Text(
                    current == nil
                        ? "Waiting for GPS"
                        : current?.heading == nil ? "Direction unavailable" : "\(nearby.count) photos"
                )
                .font(.system(size: 9)).lineLimit(1)
                Spacer(minLength: 0)
                Button {
                    radius = min(500, radius * 2)
                    recenter()
                } label: {
                    Image(systemName: "minus").frame(width: 26, height: 30)
                }.accessibilityLabel("Zoom capture map out")
                Button {
                    radius = max(15, radius / 2)
                    recenter()
                } label: {
                    Image(systemName: "plus").frame(width: 26, height: 30)
                }.accessibilityLabel("Zoom capture map in")
                MapStyleButton(style: $mapStyle)
            }.font(.caption).buttonStyle(.plain).padding(.leading, 5)
        }
        .task(id: mapSettings.token) {
            if plannedTrack != nil { offlineMaps.prepare(token: mapSettings.token) }
        }
        .task(id: photos) {
            let urls = photos
            let missing = urls.filter { !loaded.contains($0) }
            let result = await Task.detached {
                missing.compactMap { url in PhotoLocation.read(url).map { LocatedPhoto(url: url, location: $0) } }
            }.value
            guard !Task.isCancelled else { return }
            let available = Set(urls)
            located = located.filter { available.contains($0.url) } + result
            loaded = available
            if center == nil, let last = located.last {
                center = last.coordinate
                recenter()
            }
        }
        .task {
            while !Task.isCancelled {
                current = location.snapshot()
                if let current {
                    let next = coordinate(current)
                    if center == nil
                        || CLLocation(latitude: next.latitude, longitude: next.longitude).distance(
                            from: CLLocation(latitude: center!.latitude, longitude: center!.longitude)) > 2
                    {
                        center = next
                        recenter()
                    }
                }
                do { try await Task.sleep(for: .milliseconds(300)) } catch { return }
            }
        }
    }

    private var mapScene: MapScene {
        var markers: [MapMarker] = []
        var shapes = plannedTrack?.shapes ?? []
        let poses = nearby.map(\.location) + (current.map { [$0] } ?? [])
        for (index, pose) in poses.enumerated() {
            let active = current != nil && index == poses.count - 1
            let position = MapCoordinate(latitude: pose.latitude, longitude: pose.longitude)
            let color = MapColor().hex(CameraTiltPalette().color(pitch: pose.pitch))
            markers.append(MapMarker(id: "pose-\(index)", coordinate: position, color: color, selected: active))
            let corners = PhotoMapFrustum().corners(location: pose, distance: 20).map {
                MapCoordinate(latitude: $0.latitude, longitude: $0.longitude)
            }
            shapes.append(MapShape(coordinates: corners, color: color, opacity: active ? 0.22 : 0.05))
            for corner in corners {
                shapes.append(MapShape(coordinates: [position, corner], color: color, closed: false))
            }
        }
        return MapScene(
            identity: fitIdentity, style: mapStyle.style,
            markers: markers, shapes: shapes,
            focus: center.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude).circle(radius: radius) }
                ?? [], interactive: false)
    }

    private func coordinate(_ pose: PhotoLocation) -> CLLocationCoordinate2D {
        CLLocationCoordinate2D(latitude: pose.latitude, longitude: pose.longitude)
    }

    private func recenter() { fitIdentity = UUID().uuidString }
}
