import UIKit

final class TestReviewPanGestureRecognizer: UIPanGestureRecognizer {
    var touches = 1
    var phase = UIGestureRecognizer.State.began
    var delta = CGPoint.zero
    override var numberOfTouches: Int { touches }
    override var state: UIGestureRecognizer.State {
        get { phase }
        set { phase = newValue }
    }
    override func translation(in view: UIView?) -> CGPoint { delta }
    override func setTranslation(_ translation: CGPoint, in view: UIView?) { delta = translation }
}
