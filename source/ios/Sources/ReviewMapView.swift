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
                MapboxMap(
                    scene: MapScene(
                        identity: saved.id + "-\(footprint.count)", style: mapStyle.style,
                        markers: saved.review.cameras.enumerated().map { index, camera in
                            let location = transform.geographic(camera.centre)
                            return MapMarker(
                                id: "camera-\(index)",
                                coordinate: MapCoordinate(latitude: location.latitude, longitude: location.longitude))
                        },
                        shapes: [
                            MapShape(
                                coordinates: footprint.map {
                                    MapCoordinate(latitude: $0.latitude, longitude: $0.longitude)
                                })
                        ])
                )
                .overlay(alignment: .bottomLeading) {
                    MapStyleButton(style: $mapStyle).padding(10).padding(.bottom, 30)
                }
                .safeAreaInset(edge: .bottom) {
                    if !inline {
                        Text(
                            error
                                ?? "Orange: projected model bounds. GPS-derived placement; not a survey accuracy guarantee."
                        )
                        .font(.caption).padding().background(.regularMaterial)
                    }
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
}
