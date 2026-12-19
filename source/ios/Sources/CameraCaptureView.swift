import EchoDiagnostics
import SwiftUI

struct CameraCaptureView: UIViewControllerRepresentable {
    let logger: any EchoLogging
    let location: CaptureLocationService
    var referenceData: Data? = nil
    let onPhoto: @Sendable (Data) -> String?
    func makeUIViewController(context: Context) -> CameraCaptureController {
        let controller = CameraCaptureController(location: location, logger: logger, onPhoto: onPhoto)
        if let referenceData {
            controller.loadViewIfNeeded()
            controller.seedReference(referenceData)
        }
        return controller
    }
    func updateUIViewController(_ controller: CameraCaptureController, context: Context) {}
}
