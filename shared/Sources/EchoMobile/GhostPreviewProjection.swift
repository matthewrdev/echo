import CoreGraphics
import Foundation

public enum GhostPreviewProjection {
    /// Converts a normalized reference-to-frame homography into preview pixel coordinates.
    public static func matrix(_ homography: [Double], source: CGSize, preview: CGSize, frameAspect: Double) -> [Double]?
    {
        guard homography.count == 9, homography.allSatisfy(\.isFinite), source.width > 0, source.height > 0,
            preview.width > 0, preview.height > 0, frameAspect.isFinite, frameAspect > 0
        else { return nil }
        let width = max(preview.width, preview.height * frameAspect)
        let height = width / frameAspect
        let offsetX = (preview.width - width) / 2
        let offsetY = (preview.height - height) / 2
        let h = homography
        return [
            (width * h[0] + offsetX * h[6]) / source.width,
            (width * h[1] + offsetX * h[7]) / source.height,
            width * h[2] + offsetX * h[8],
            (height * h[3] + offsetY * h[6]) / source.width,
            (height * h[4] + offsetY * h[7]) / source.height,
            height * h[5] + offsetY * h[8],
            h[6] / source.width, h[7] / source.height, h[8],
        ]
    }
}
