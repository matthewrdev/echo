import EchoMaps
import SwiftUI

public struct QualityConnectionDiagram: View {
    let review: DesktopReview
    @Binding var selected: String?

    public var body: some View {
        if review.georeferenced, let origin = review.origin {
            let transform = MobileGeographicTransform(origin: origin)
            let coordinates = Dictionary(
                uniqueKeysWithValues: review.cameras.map { camera in
                    let location = transform.geographic(camera.centre)
                    return (camera.id, MapCoordinate(latitude: location.latitude, longitude: location.longitude))
                })
            MapboxMap(
                scene: MapScene(
                    identity: review.runId, style: "outdoors-v12",
                    markers: review.cameras.compactMap { camera in
                        coordinates[camera.id].map {
                            MapMarker(id: camera.id, coordinate: $0, selected: selected == camera.id)
                        }
                    },
                    shapes: (review.quality?.connections ?? []).compactMap { edge in
                        guard let a = coordinates[edge.a], let b = coordinates[edge.b] else { return nil }
                        return MapShape(
                            coordinates: [a, b],
                            color: selected == edge.a || selected == edge.b ? "#ff9500" : "#1686ff", closed: false)
                    }, controlBottomInset: 0)
            ) { event in
                if event.kind == "select" { selected = event.ids?.first }
            }
        } else {
            localDiagram
        }
    }

    private var localDiagram: some View {
        GeometryReader { geometry in
            let layout = QualityDiagramLayout(review: review, size: geometry.size)
            Canvas { context, _ in
                for point in layout.points {
                    context.fill(
                        Path(ellipseIn: CGRect(x: point.x, y: point.y, width: 2, height: 2)),
                        with: .color(.gray.opacity(0.3)))
                }
                for edge in review.quality?.connections ?? [] {
                    guard let a = layout.cameras[edge.a], let b = layout.cameras[edge.b] else { continue }
                    var path = Path()
                    path.move(to: a)
                    path.addLine(to: b)
                    let highlighted = selected == edge.a || selected == edge.b
                    context.stroke(
                        path, with: .color(highlighted ? .orange : .blue.opacity(0.15)),
                        lineWidth: highlighted ? 2 : 0.6)
                }
                for (id, point) in layout.cameras {
                    context.fill(
                        Path(ellipseIn: CGRect(x: point.x - 3, y: point.y - 3, width: 6, height: 6)),
                        with: .color(id == selected ? .orange : .blue))
                }
            }.background(Color.gray.opacity(0.06))
                .contentShape(Rectangle())
                .onTapGesture { point in
                    selected =
                        layout.cameras.min {
                            hypot($0.value.x - point.x, $0.value.y - point.y)
                                < hypot($1.value.x - point.x, $1.value.y - point.y)
                        }?.key
                }
        }.accessibilityLabel("Camera connections. Select a photo below for its statistics.")
    }
}
