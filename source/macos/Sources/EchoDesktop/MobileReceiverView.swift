import CoreImage.CIFilterBuiltins
import SwiftUI

struct MobileReceiverView: View {
    @ObservedObject var model: MobileReceiverModel
    let project: String
    @Environment(\.dismiss) private var dismiss
    @State private var address = ""

    var body: some View {
        VStack(spacing: 16) {
            Text("Connect to iPhone").font(.title2.bold())
            if let pairing = model.pairing {
                Text("Connect to \(pairing.projectName)").font(.headline)
                if pairing.addresses.isEmpty {
                    Text("Connect this Mac to Wi-Fi, then close and reopen this window.")
                } else {
                    Picker("Mac address", selection: $address) {
                        ForEach(pairing.addresses, id: \.self) { Text($0).tag($0) }
                    }
                    if let code = try? pairing.code(address: address), let image = qr(code) {
                        Image(nsImage: image).interpolation(.none).resizable().frame(width: 260, height: 260)
                            .padding(12).background(.white).accessibilityLabel("Echo mobile pairing QR code")
                        Button("Copy pairing code") {
                            NSPasteboard.general.clearContents()
                            NSPasteboard.general.setString(code, forType: .string)
                        }
                    }
                    Text(
                        "On the same Wi-Fi, open Workflow → Link to Mac project or Sync with Mac on iPhone. Scan this code to sync settings, artefacts, filters and boundaries. Photo transfers are optional."
                    )
                    .fixedSize(horizontal: false, vertical: true)
                    Text(
                        "Keep this window open until the transfer finishes. You can also use this code for Send to Mac, Import from Mac or Get desktop results. Closing this window ends pairing."
                    )
                    .fixedSize(horizontal: false, vertical: true)
                    .foregroundStyle(.secondary)
                }
            } else if let error = model.error {
                Text(error).foregroundStyle(.red).textSelection(.enabled)
            } else {
                ProgressView("Starting secure receiver…")
            }
            Button("Done") { dismiss() }.keyboardShortcut(.cancelAction)
        }
        .padding(24).frame(width: 480)
        .onAppear { model.start(project: project) }
        .onChange(of: model.pairing?.addresses) { _, addresses in address = addresses?.first ?? "" }
        .onDisappear { model.stop() }
    }

    private func qr(_ text: String) -> NSImage? {
        let filter = CIFilter.qrCodeGenerator()
        filter.message = Data(text.utf8)
        filter.correctionLevel = "M"
        guard let output = filter.outputImage,
            let image = CIContext().createCGImage(output, from: output.extent)
        else { return nil }
        return NSImage(cgImage: image, size: NSSize(width: image.width, height: image.height))
    }
}
