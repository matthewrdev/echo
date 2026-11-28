import UIKit

#if DEBUG
    import Ansight
#endif

final class CameraPreviewSurface: UIView {
    var snapshot: CGImage?
}

#if DEBUG
    extension CameraPreviewSurface: AnsightScreenSnapshotProviding {
        func ansightScreenSnapshot() -> UIImage? {
            guard let snapshot, bounds.width > 0, bounds.height > 0 else { return nil }
            let scale = max(bounds.width / Double(snapshot.width), bounds.height / Double(snapshot.height))
            let size = CGSize(width: Double(snapshot.width) * scale, height: Double(snapshot.height) * scale)
            let format = UIGraphicsImageRendererFormat()
            format.scale = 1
            return UIGraphicsImageRenderer(size: bounds.size, format: format).image { _ in
                UIImage(cgImage: snapshot).draw(
                    in: CGRect(
                        x: (bounds.width - size.width) / 2, y: (bounds.height - size.height) / 2,
                        width: size.width, height: size.height))
            }
        }
    }
#endif
