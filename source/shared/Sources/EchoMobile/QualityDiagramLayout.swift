import CoreGraphics
import Foundation

public struct QualityDiagramLayout {
    public let cameras: [String: CGPoint]
    public let points: [CGPoint]

    public init(review: DesktopReview, size: CGSize) {
        let cameras = review.cameras.filter { $0.centre.count == 3 && $0.centre.allSatisfy(\.isFinite) }
        let points = review.points.filter { $0.count == 3 && $0.allSatisfy(\.isFinite) }
        let locations = cameras.map(\.centre) + points
        let xs = locations.map { $0[0] }
        let zs = locations.map { $0[2] }
        let minX = xs.min() ?? 0
        let minZ = zs.min() ?? 0
        let width = max(0.001, (xs.max() ?? 1) - minX)
        let height = max(0.001, (zs.max() ?? 1) - minZ)
        let scale = min(max(1, size.width - 30) / width, max(1, size.height - 30) / height)
        let offsetX = (size.width - width * scale) / 2
        let offsetY = (size.height - height * scale) / 2
        func location(_ p: [Double]) -> CGPoint {
            CGPoint(x: offsetX + (p[0] - minX) * scale, y: offsetY + (p[2] - minZ) * scale)
        }
        self.cameras = Dictionary(cameras.map { ($0.id, location($0.centre)) }, uniquingKeysWith: { first, _ in first })
        self.points = stride(from: 0, to: points.count, by: max(1, points.count / 2000)).map { location(points[$0]) }
    }
}
