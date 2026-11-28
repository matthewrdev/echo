import VisionKit

final class PairingScannerDelegate: NSObject, DataScannerViewControllerDelegate {
    private let onCode: (String) -> Void
    private var finished = false
    init(onCode: @escaping (String) -> Void) { self.onCode = onCode }
    func dataScanner(
        _ scanner: DataScannerViewController, didAdd addedItems: [RecognizedItem], allItems: [RecognizedItem]
    ) {
        guard !finished else { return }
        for item in addedItems {
            if case .barcode(let barcode) = item, let value = barcode.payloadStringValue {
                finished = true
                scanner.stopScanning()
                onCode(value)
                return
            }
        }
    }
}
