import SwiftUI
import UIKit

struct AtlasZoomView: UIViewRepresentable {
    let image: UIImage

    func makeCoordinator() -> AtlasZoomCoordinator { AtlasZoomCoordinator() }

    func makeUIView(context: Context) -> AtlasScrollView {
        let scroll = AtlasScrollView()
        scroll.delegate = context.coordinator
        scroll.minimumZoomScale = 1
        scroll.maximumZoomScale = 12
        scroll.imageView.contentMode = .scaleAspectFit
        scroll.addSubview(scroll.imageView)
        return scroll
    }

    func updateUIView(_ scroll: AtlasScrollView, context: Context) {
        scroll.imageView.image = image
    }
}
