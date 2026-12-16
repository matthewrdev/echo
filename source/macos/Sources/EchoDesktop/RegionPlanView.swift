import EchoMaps
import MapKit
import SwiftUI

struct RegionPlanView: View {
    let scene: MapScene
    let raster: NSImage?
    @Binding var selection: String?
    @State private var zoom = 1.0
    @State private var offset = CGSize.zero
    @GestureState private var drag = CGSize.zero

    var body: some View {
        GeometryReader { geometry in
            let size = geometry.size
            let project = projection(size)
            Canvas { context, _ in
                if let image = scene.image, let raster, image.corners.count == 4 {
                    let start = project(image.corners[0])
                    let end = project(image.corners[2])
                    context.opacity = image.opacity
                    context.draw(
                        Image(nsImage: raster),
                        in: CGRect(
                            x: start.x, y: start.y,
                            width: end.x - start.x, height: end.y - start.y))
                    context.opacity = 1
                }
                for shape in scene.shapes {
                    var path = Path()
                    path.addLines(shape.coordinates.map(project))
                    let tint = color(shape.color)
                    if shape.closed {
                        path.closeSubpath()
                        context.fill(path, with: .color(tint.opacity(shape.opacity)))
                    }
                    context.stroke(path, with: .color(tint), lineWidth: shape.closed ? 2 : 1)
                }
                for marker in scene.markers {
                    let p = project(marker.coordinate)
                    let r: CGFloat = marker.selected ? 7 : 4
                    let dot = Path(ellipseIn: CGRect(x: p.x - r, y: p.y - r, width: 2 * r, height: 2 * r))
                    context.fill(dot, with: .color(color(marker.color)))
                    context.stroke(dot, with: .color(.white), lineWidth: marker.selected ? 3 : 1)
                }
            }
            .background(Color(white: 0.14)).contentShape(Rectangle())
            .gesture(
                DragGesture().updating($drag) { value, state, _ in state = value.translation }
                    .onEnded { value in
                        offset.width += value.translation.width
                        offset.height += value.translation.height
                    }
            )
            .onTapGesture { location in
                selection =
                    scene.markers.last { marker in
                        let p = project(marker.coordinate)
                        return hypot(p.x - location.x, p.y - location.y) < 9
                    }?.id
            }
            .overlay(alignment: .topTrailing) {
                HStack {
                    Text("Offline").font(.caption)
                    Button("Zoom out", systemImage: "minus") { scale(0.5) }.disabled(zoom <= 0.03125)
                    Button("Zoom in", systemImage: "plus") { scale(2) }.disabled(zoom >= 128)
                }.labelStyle(.iconOnly).padding(6).background(.regularMaterial, in: Capsule()).padding(10)
            }
        }
    }

    private func scale(_ factor: Double) {
        zoom *= factor
        offset.width *= factor
        offset.height *= factor
    }

    private func projection(_ size: CGSize) -> (MapCoordinate) -> CGPoint {
        let focus =
            scene.focus.isEmpty ? scene.markers.map(\.coordinate) + scene.shapes.flatMap(\.coordinates) : scene.focus
        func point(_ c: MapCoordinate) -> MKMapPoint {
            MKMapPoint(CLLocationCoordinate2D(latitude: c.latitude, longitude: c.longitude))
        }
        let points = (focus.isEmpty ? (scene.image?.corners ?? []) : focus).map(point)
        let x = points.map(\.x)
        let y = points.map(\.y)
        let left = x.min() ?? 0
        let right = x.max() ?? 0
        let top = y.min() ?? 0
        let bottom = y.max() ?? 0
        let factor = zoom * 0.82 * min(size.width / max(300, right - left), size.height / max(300, bottom - top))
        let cx = size.width / 2 + offset.width + drag.width
        let cy = size.height / 2 + offset.height + drag.height
        return { c in
            let p = point(c)
            return CGPoint(x: cx + (p.x - (left + right) / 2) * factor, y: cy + (p.y - (top + bottom) / 2) * factor)
        }
    }

    private func color(_ hex: String) -> Color {
        let rgb = Int(hex.dropFirst(), radix: 16) ?? 0xffffff
        return Color(red: Double(rgb >> 16) / 255, green: Double((rgb >> 8) & 255) / 255, blue: Double(rgb & 255) / 255)
    }
}
