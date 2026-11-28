import UIKit

final class CaptureMatchQualityIndicator: UIView {
    override init(frame: CGRect) {
        super.init(frame: frame)
        layer.cornerRadius = 3
        isAccessibilityElement = true
        accessibilityLabel = "Match quality"
        update(quality: 0, available: false)
    }

    required init?(coder: NSCoder) { fatalError("Use init(frame:)") }

    func update(quality: Double, available: Bool) {
        backgroundColor = available ? Self.color(quality) : .systemGray
        accessibilityValue =
            !available
            ? "No comparison available" : quality >= 0.8 ? "Strong" : quality >= 0.5 ? "Reliable" : "Weak or uncertain"
    }

    static func color(_ quality: Double) -> UIColor {
        quality >= 0.8 ? .systemBlue : quality >= 0.5 ? .systemGreen : .systemYellow
    }
}
