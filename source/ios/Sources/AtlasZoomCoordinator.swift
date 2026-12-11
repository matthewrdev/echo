import UIKit

final class AtlasZoomCoordinator: NSObject, UIScrollViewDelegate {
    func viewForZooming(in scrollView: UIScrollView) -> UIView? { (scrollView as? AtlasScrollView)?.imageView }
}
