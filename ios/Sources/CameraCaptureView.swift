import SwiftUI

struct CameraCaptureView: UIViewControllerRepresentable {
    let location: CaptureLocationService
    let onPhoto: (Data) -> String?
    func makeUIViewController(context: Context) -> CameraCaptureController {
        CameraCaptureController(location: location, onPhoto: onPhoto)
    }
    func updateUIViewController(_ controller: CameraCaptureController, context: Context) {}
}
