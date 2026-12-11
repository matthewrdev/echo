import SceneKit

final class ReviewSceneSurface: SCNView {
    var didResize: (() -> Void)?
    private var previousSize = CGSize.zero

    override func layoutSubviews() {
        super.layoutSubviews()
        if bounds.size != previousSize {
            previousSize = bounds.size
            didResize?()
        }
    }
}
