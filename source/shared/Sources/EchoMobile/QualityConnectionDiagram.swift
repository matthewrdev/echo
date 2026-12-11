import SwiftUI

public struct QualityConnectionDiagram: View {
    let review: DesktopReview
    @Binding var selected: String?

    public var body: some View {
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
