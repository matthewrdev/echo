import EchoRendering
import SwiftUI
import simd

struct MeshSectionPlot: View {
    let lines: [MeshSection]
    let normal: SIMD3<Double>

    var body: some View {
        Canvas(rendersAsynchronously: true) { context, size in
            func project(_ p: SIMD3<Double>) -> SIMD2<Double> {
                if normal.y == 1 { return SIMD2(p.x, p.z) }
                return SIMD2(p.x * normal.z - p.z * normal.x, -p.y)
            }
            var low = SIMD2<Double>(repeating: .infinity)
            var high = -low
            for line in lines {
                let a = project(line.start)
                let b = project(line.end)
                low = simd_min(low, simd_min(a, b))
                high = simd_max(high, simd_max(a, b))
            }
            let centre = (low + high) * 0.5
            let span = simd_max(high - low, SIMD2(repeating: 1e-9))
            let scale = min(size.width / span.x, size.height / span.y) * 0.95
            func point(_ vertex: SIMD3<Double>) -> CGPoint {
                let offset = (project(vertex) - centre) * scale
                return CGPoint(x: size.width / 2 + offset.x, y: size.height / 2 + offset.y)
            }
            var path = Path()
            for line in lines {
                path.move(to: point(line.start))
                path.addLine(to: point(line.end))
            }
            context.stroke(path, with: .color(.primary), lineWidth: 1)
        }.frame(height: 180).background(.quaternary, in: RoundedRectangle(cornerRadius: 6))
            .accessibilityLabel(normal.y == 1 ? "Plan view of section lines" : "Vertical section profile")
    }
}
