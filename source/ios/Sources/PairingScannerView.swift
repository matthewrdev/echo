import SwiftUI
import VisionKit

struct PairingScannerView: UIViewControllerRepresentable {
    let onCode: (String) -> Void
    func makeCoordinator() -> PairingScannerDelegate { PairingScannerDelegate(onCode: onCode) }
    func makeUIViewController(context: Context) -> DataScannerViewController {
        let scanner = DataScannerViewController(
            recognizedDataTypes: [.barcode(symbologies: [.qr])], qualityLevel: .balanced,
            recognizesMultipleItems: false, isGuidanceEnabled: true, isHighlightingEnabled: true)
        scanner.delegate = context.coordinator
        return scanner
    }
    func updateUIViewController(_ scanner: DataScannerViewController, context: Context) { try? scanner.startScanning() }
    static func dismantleUIViewController(_ scanner: DataScannerViewController, coordinator: PairingScannerDelegate) {
        scanner.stopScanning()
    }
}
