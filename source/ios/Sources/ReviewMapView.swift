import CoreLocation
import EchoMaps
import EchoMobile
import SwiftUI

struct ReviewMapView: View {
    let saved: SavedDesktopReview
    var inline = false
    @AppStorage("echo.mobile.mapStyle") private var mapStyle = MobileMapStyle.terrain
    @State private var footprint: [CLLocationCoordinate2D] = []
    @State private var error: String?
    @State private var selected: String?
    @State private var showFrustums = true
    @State private var frustumSettings = false
    @State private var distance = 20.0
    @State private var fitIdentity = UUID().uuidString
    @EnvironmentObject private var offlineMaps: OfflineFieldMapModel
    @EnvironmentObject private var mapSettings: MapboxSettings

    var body: some View {
        if inline {
            content
        } else {
            content.navigationTitle("Model on map")
        }
    }

    private var content: some View {
        Group {
            if let origin = saved.review.origin, saved.review.georeferenced {
                let transform = MobileGeographicTransform(origin: origin)
                Group {
                    if !mapSettings.token.hasPrefix("pk.") {
                        MapboxMap(scene: mapScene(transform))
                    } else if !offlineMaps.ready {
                        ProgressView("Preparing map…")
                    } else {
                        OfflineFieldMapCanvas(
                            scene: mapScene(transform), onSelect: { id in selected = selected == id ? nil : id },
                            onPick: { _ in })
                    }
                }
                .overlay(alignment: .bottomTrailing) {
                    VStack(spacing: 10) {
                        MapStyleButton(style: $mapStyle)
                        Button("Camera frustums", systemImage: "viewfinder") { frustumSettings = true }
                        Button("Fit capture", systemImage: "arrow.up.left.and.arrow.down.right") {
                            fitIdentity = UUID().uuidString
                        }
                    }.labelStyle(.iconOnly).buttonStyle(.bordered).buttonBorderShape(.circle)
                        .controlSize(.large).padding(8).background(
                            .regularMaterial, in: RoundedRectangle(cornerRadius: 24)
                        )
                        .padding(.trailing, 12).padding(.bottom, 34)
                }
                .overlay(alignment: .bottomLeading) {
                    if let photo = saved.review.photos.first(where: { $0.id == selected }) {
                        VStack {
                            QualityPhotoThumbnail(url: saved.photoURL(photo)).frame(width: 130, height: 90)
                            Text(photo.name).font(.caption).lineLimit(1).frame(width: 130)
                        }.padding(8).background(.regularMaterial, in: RoundedRectangle(cornerRadius: 12)).padding(12)
                    }
                }
                .overlay(alignment: .top) {
                    if let error { Text(error).font(.caption).padding().background(.regularMaterial) }
                }
                .onAppear { offlineMaps.configure(token: mapSettings.token, regionID: "review-" + saved.id) }
                .onChange(of: mapSettings.token) { _, token in
                    offlineMaps.configure(token: token, regionID: "review-" + saved.id)
                }
                .sheet(isPresented: $frustumSettings) {
                    NavigationStack {
                        Form {
                            Toggle("Show camera frustums", isOn: $showFrustums)
                            LabeledContent("Distance", value: "\(Int(distance)) m")
                            Slider(value: $distance, in: 1...100)
                        }.navigationTitle("Camera frustums").navigationBarTitleDisplayMode(.inline)
                            .toolbar { Button("Done") { frustumSettings = false } }
                    }.presentationDetents([.medium])
                }
                .task {
                    do {
                        let url = saved.modelURL
                        let points = saved.review.points
                        let bounds = try await Task.detached {
                            if FileManager.default.fileExists(atPath: url.path) {
                                return MobileMeshInspection(mesh: try MobileMeshReader().read(url)).bounds
                            }
                            guard !points.isEmpty else { throw MobileError("No model footprint is available.") }
                            return MobileMeshBounds(
                                minimum: SIMD3((0..<3).map { axis in points.map { $0[axis] }.min()! }),
                                maximum: SIMD3((0..<3).map { axis in points.map { $0[axis] }.max()! }))
                        }.value
                        footprint = [
                            [bounds.minimum.x, 0, bounds.minimum.z], [bounds.maximum.x, 0, bounds.minimum.z],
                            [bounds.maximum.x, 0, bounds.maximum.z], [bounds.minimum.x, 0, bounds.maximum.z],
                        ].map {
                            let position = transform.geographic($0)
                            return CLLocationCoordinate2D(latitude: position.latitude, longitude: position.longitude)
                        }
                        fitIdentity = UUID().uuidString
                    } catch { self.error = error.localizedDescription }
                }
            } else {
                ContentUnavailableView(
                    "Geographic placement unavailable", systemImage: "map",
                    description: Text(
                        "This result has local coordinates or predates saved geographic origins. Reprocess or download a newer desktop review."
                    ))
            }
        }
    }
    private func mapScene(_ transform: MobileGeographicTransform) -> MapScene {
        var markers: [MapMarker] = []
        var shapes = [
            MapShape(coordinates: footprint.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) })
        ]
        for camera in saved.review.cameras {
            let pose = ReviewCameraPose(
                camera: camera, statistics: saved.review.quality?.photos.first { $0.id == camera.imageId })
            let location = transform.geographic(camera.centre)
            let position = MapCoordinate(latitude: location.latitude, longitude: location.longitude)
            let pitch = asin(min(1, max(-1, pose.forward.y))) * 180 / .pi
            let color = MapColor().hex(CameraTiltPalette().color(pitch: pitch))
            markers.append(
                MapMarker(id: camera.imageId, coordinate: position, color: color, selected: selected == camera.imageId))
            if showFrustums || selected == camera.imageId {
                let corners = pose.corners(distance: distance).map { point in
                    let location = transform.geographic([point.x, point.y, point.z])
                    return MapCoordinate(latitude: location.latitude, longitude: location.longitude)
                }
                shapes.append(
                    MapShape(coordinates: corners, color: color, opacity: selected == camera.imageId ? 0.3 : 0.07))
                for corner in corners {
                    shapes.append(MapShape(coordinates: [position, corner], color: color, closed: false))
                }
            }
        }
        return MapScene(identity: fitIdentity, style: mapStyle.style, markers: markers, shapes: shapes)
    }

}
