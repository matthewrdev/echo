import UIKit

final class CaptureFeatureOverlay: UIView {
    var correspondences: [CaptureGuidanceCorrespondence] = [] { didSet { setNeedsDisplay() } }
    var lines: [CaptureGuidanceLine] = [] { didSet { setNeedsDisplay() } }
    var aspect = 1.0
    var quality = 0.0

    override func draw(_ rect: CGRect) {
        guard aspect > 0, let context = UIGraphicsGetCurrentContext() else { return }
        let width = max(bounds.width, bounds.height * aspect)
        let height = width / aspect
        let offsetX = (bounds.width - width) / 2
        let offsetY = (bounds.height - height) / 2
        let path = CGMutablePath()
        for line in lines {
            path.move(to: CGPoint(x: offsetX + line.start.x * width, y: offsetY + line.start.y * height))
            path.addLine(to: CGPoint(x: offsetX + line.end.x * width, y: offsetY + line.end.y * height))
        }
        for match in correspondences {
            let end = CGPoint(x: offsetX + match.current.x * width, y: offsetY + match.current.y * height)
            let dx = (match.current.x - match.reference.x) * width
            let dy = (match.current.y - match.reference.y) * height
            let length = hypot(dx, dy)
            if length < 2 {
                // A stationary verified feature gets a short stroke, not a fabricated motion vector.
                path.move(to: CGPoint(x: end.x - 3, y: end.y))
                path.addLine(to: CGPoint(x: end.x + 3, y: end.y))
            } else {
                let ux = dx / length
                let uy = dy / length
                let trail = min(length, 28)
                path.move(to: CGPoint(x: end.x - ux * trail, y: end.y - uy * trail))
                path.addLine(to: end)
                path.move(to: CGPoint(x: end.x - ux * 4 - uy * 3, y: end.y - uy * 4 + ux * 3))
                path.addLine(to: end)
                path.addLine(to: CGPoint(x: end.x - ux * 4 + uy * 3, y: end.y - uy * 4 - ux * 3))
            }
        }
        context.setLineCap(.round)
        context.setStrokeColor(UIColor.black.withAlphaComponent(0.45).cgColor)
        context.setLineWidth(3.5)
        context.addPath(path)
        context.strokePath()
        context.setStrokeColor(CaptureMatchQualityIndicator.color(quality).cgColor)
        context.setLineWidth(1.5)
        context.addPath(path)
        context.strokePath()
    }
}
