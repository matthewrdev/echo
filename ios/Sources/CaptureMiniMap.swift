import CoreLocation
import EchoMobile
import MapKit
import SwiftUI

struct CaptureMiniMap<Handle: View>: View {
    @ObservedObject var location: CaptureLocationService
    let photos: [URL]
    let hide: () -> Void
    @ViewBuilder let handle: () -> Handle
    @AppStorage("capture-mini-map-satellite") private var satellite = true
    @State private var located: [LocatedPhoto] = []
    @State private var loaded: Set<URL> = []
    @State private var current: PhotoLocation?
    @State private var position: MapCameraPosition = .automatic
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
            Map(position: $position, interactionModes: []) {
                ForEach(nearby) { photo in
                    frustum(photo.location, current: false)
                    Annotation("Saved photograph", coordinate: photo.coordinate) {
                        Circle().fill(CameraTiltPalette().color(pitch: photo.location.pitch))
                            .frame(width: 5, height: 5).overlay { Circle().stroke(.white, lineWidth: 0.5) }
                    }
                }
                if let current {
                    frustum(current, current: true)
                    Annotation("Current camera", coordinate: coordinate(current)) {
                        Circle().fill(CameraTiltPalette().color(pitch: current.pitch))
                            .frame(width: 10, height: 10)
                            .overlay { Circle().stroke(.white, lineWidth: 2) }
                            .padding(3).background(.blue, in: Circle())
                    }
                }
            }
            .mapStyle(satellite ? .hybrid(elevation: .flat) : .standard(elevation: .flat))
            .mapControlVisibility(.hidden)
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
                Button {
                    satellite.toggle()
                } label: {
                    Image(systemName: satellite ? "map" : "globe.americas.fill")
                }
                .accessibilityLabel(satellite ? "Use road map" : "Use satellite map")
                .frame(width: 30, height: 30)
            }.font(.caption).buttonStyle(.plain).padding(.leading, 5)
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

    @MapContentBuilder private func frustum(_ pose: PhotoLocation, current: Bool) -> some MapContent {
        let corners = PhotoMapFrustum().corners(location: pose, distance: 20)
        let color = CameraTiltPalette().color(pitch: pose.pitch)
        if !corners.isEmpty {
            MapPolygon(coordinates: corners).foregroundStyle(color.opacity(current ? 0.22 : 0.05))
                .stroke(color.opacity(current ? 1 : 0.35), lineWidth: current ? 2 : 0.5)
            ForEach(corners.indices, id: \.self) { index in
                MapPolyline(coordinates: [coordinate(pose), corners[index]])
                    .stroke(color.opacity(current ? 0.9 : 0.2), lineWidth: current ? 1.5 : 0.5)
            }
        }
    }

    private func coordinate(_ pose: PhotoLocation) -> CLLocationCoordinate2D {
        CLLocationCoordinate2D(latitude: pose.latitude, longitude: pose.longitude)
    }

    private func recenter() {
        guard let center else { return }
        position = .region(
            MKCoordinateRegion(center: center, latitudinalMeters: radius * 2, longitudinalMeters: radius * 2))
    }
}
