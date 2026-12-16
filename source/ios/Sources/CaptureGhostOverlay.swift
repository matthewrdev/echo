import EchoMobile
import UIKit

/// Keeps the previous photo fixed in Ghost and projects it into the live preview in Guided.
final class CaptureGhostOverlay: UIView {
    private let imageView = UIImageView()
    private var warp: CaptureGuidanceWarp?
    private var aspect = 1.0
    private var generation = 0
    var mode: CaptureGuidanceMode = .off {
        didSet {
            if mode != .guided { warp = nil }
            refresh()
        }
    }
    var opacity = 0.25 { didSet { refresh() } }

    override init(frame: CGRect) {
        super.init(frame: frame)
        isUserInteractionEnabled = false
        clipsToBounds = true
        imageView.contentMode = .scaleToFill
        imageView.layer.anchorPoint = .zero
        addSubview(imageView)
        isHidden = true
    }

    required init?(coder: NSCoder) { fatalError("Use init(frame:)") }

    func setReference(_ image: UIImage?) {
        imageView.image = image
        warp = nil
        generation += 1
        refresh()
    }

    func update(_ value: CaptureGuidanceWarp?, aspect: Double) {
        self.warp = value
        self.aspect = aspect
        generation += 1
        let current = generation
        refresh()
        // A stale registration is worse than no ghost while the camera is moving.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.7) { [weak self] in
            guard let self, self.generation == current else { return }
            self.warp = nil
            self.refresh()
        }
    }

    override func layoutSubviews() {
        super.layoutSubviews()
        refresh()
    }

    private func refresh() {
        guard mode != .off, let image = imageView.image else {
            isHidden = true
            return
        }
        if mode == .ghost {
            imageView.layer.transform = CATransform3DIdentity
            imageView.contentMode = .scaleAspectFill
            imageView.frame = bounds
            imageView.alpha = opacity
            isHidden = false
            return
        }
        guard let warp,
            let matrix = GhostPreviewProjection.matrix(
                warp.matrix, source: image.size, preview: bounds.size, frameAspect: aspect)
        else {
            isHidden = true
            return
        }
        var transform = CATransform3DIdentity
        transform.m11 = matrix[0]
        transform.m21 = matrix[1]
        transform.m41 = matrix[2]
        transform.m12 = matrix[3]
        transform.m22 = matrix[4]
        transform.m42 = matrix[5]
        transform.m14 = matrix[6]
        transform.m24 = matrix[7]
        transform.m44 = matrix[8]
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        imageView.contentMode = .scaleToFill
        imageView.bounds = CGRect(origin: .zero, size: image.size)
        imageView.layer.position = .zero
        imageView.layer.transform = transform
        imageView.alpha = opacity
        isHidden = false
        CATransaction.commit()
    }
}
