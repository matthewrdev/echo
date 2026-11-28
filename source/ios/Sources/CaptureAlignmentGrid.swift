import SwiftUI

struct CaptureAlignmentGrid: View {
    var body: some View {
        Canvas { context, size in
            var path = Path()
            for part in 1...2 {
                let x = size.width * Double(part) / 3
                let y = size.height * Double(part) / 3
                path.move(to: CGPoint(x: x, y: 0))
                path.addLine(to: CGPoint(x: x, y: size.height))
                path.move(to: CGPoint(x: 0, y: y))
                path.addLine(to: CGPoint(x: size.width, y: y))
            }
            context.stroke(path, with: .color(.black.opacity(0.35)), lineWidth: 1.5)
            context.stroke(path, with: .color(.white.opacity(0.65)), lineWidth: 0.5)
        }.allowsHitTesting(false).accessibilityHidden(true)
    }
}
