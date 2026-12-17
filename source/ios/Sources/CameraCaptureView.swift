import EchoDiagnostics
import SwiftUI

struct CameraCaptureView: UIViewControllerRepresentable {
    let logger: any EchoLogging
    let location: CaptureLocationService
    let onPhoto: @Sendable (Data) -> String?
    func makeUIViewController(context: Context) -> CameraCaptureController {
        CameraCaptureController(location: location, logger: logger, onPhoto: onPhoto)
    }
    func updateUIViewController(_ controller: CameraCaptureController, context: Context) {}
}
