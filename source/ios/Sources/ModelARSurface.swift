import ARKit
import SwiftUI

struct ModelARSurface: UIViewControllerRepresentable {
    let geometry: SCNGeometry
    let placement: ModelPlacement
    let fullSize: Bool
    let report: (String) -> Void

    func makeUIViewController(context: Context) -> ModelARController {
        let controller = ModelARController()
        controller.configure(geometry: geometry, placement: placement, report: report)
        return controller
    }

    func updateUIViewController(_ controller: ModelARController, context: Context) {
        controller.setScale(placement.scale(fullSize: fullSize))
    }
}
