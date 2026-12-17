import EchoMobile
import SwiftUI
import VisionKit

struct PairingControls: View {
    @Binding var candidate: DesktopPairing?
    @Binding var message: String?
    let working: Bool
    let connect: (DesktopPairing) -> Void
    @State private var scanning = false
    @State private var scannedCode: String?

    var body: some View {
        Group {
            if let candidate {
                Label(candidate.projectName, systemImage: "laptopcomputer")
            }
            if DataScannerViewController.isSupported {
                // A Group distributes sheet modifiers to every form row. Use one stable presenter.
                Button("Scan pairing QR code", systemImage: "qrcode.viewfinder") {
                    guard DataScannerViewController.isAvailable else {
                        message = "Camera unavailable. Check camera access for Echo or paste the pairing code."
                        return
                    }
                    scannedCode = nil
                    scanning = true
                }
                .sheet(isPresented: $scanning, onDismiss: finishScan) {
                    NavigationStack {
                        PairingScannerView { value in
                            guard scanning else { return }
                            scannedCode = value
                            scanning = false
                        }
                        .navigationTitle("Scan the code on your Mac")
                        .toolbar {
                            ToolbarItem(placement: .cancellationAction) {
                                Button("Cancel") { scanning = false }
                            }
                        }
                    }
                }
            }
            HStack {
                Text("Pairing code")
                Spacer()
                PasteButton(payloadType: String.self) { values in
                    if let value = values.first { accept(value, scanned: false) }
                }
            }
            Button("Connect") {
                if let candidate { connect(candidate) }
            }.disabled(candidate == nil)
        }
        .disabled(working)
    }

    private func finishScan() {
        guard let scannedCode else { return }
        self.scannedCode = nil
        accept(scannedCode, scanned: true)
    }

    private func accept(_ value: String, scanned: Bool) {
        guard !working else { return }
        do {
            let decoded = try DesktopPairing.decodeCode(value)
            candidate = decoded
            message = nil
            if scanned { connect(decoded) }
        } catch {
            candidate = nil
            message = error.localizedDescription
        }
    }
}
