import CoreImage.CIFilterBuiltins
import SwiftUI

struct MobileReceiverView: View {
    @ObservedObject var model: MobileReceiverModel
    let project: String
    @Environment(\.dismiss) private var dismiss
    @State private var address = ""
    @State private var code: String?
    @State private var image: NSImage?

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
                    if let code, let image {
                        Image(nsImage: image).interpolation(.none).resizable().frame(width: 260, height: 260)
                            .padding(12).background(.white).accessibilityLabel("Echo mobile pairing QR code")
                        Button("Copy pairing code") {
                            NSPasteboard.general.clearContents()
                            NSPasteboard.general.setString(code, forType: .string)
                        }
                    }
                    if let progress = model.progress {
                        VStack(alignment: .leading, spacing: 6) {
                            HStack {
                                if progress.activeRequests > 0 {
                                    ProgressView().controlSize(.small)
                                }
                                Text(progress.status).font(.headline)
                            }
                            if progress.receivedBytes > 0 || progress.activeUploads > 0 {
                                Text(progress.summary).monospacedDigit()
                            }
                            if progress.failedUploads > 0 {
                                Text("Failed upload attempts this session: \(progress.failedUploads)")
                                    .foregroundStyle(.orange)
                            }
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(12)
                        .background(.quaternary, in: RoundedRectangle(cornerRadius: 10))
                    } else {
                        Text("Waiting for iPhone").font(.headline)
                        Text(
                            "On the same Wi-Fi, open Workflow → Sync with Mac or Link to Mac project on iPhone and scan this code."
                        )
                        .fixedSize(horizontal: false, vertical: true)
                    }
                    Text("Keep this window open until your iPhone confirms completion. Closing it ends pairing.")
                        .fixedSize(horizontal: false, vertical: true)
                        .foregroundStyle(.secondary)
                }
            } else if let error = model.error {
                Text(error).foregroundStyle(.red).textSelection(.enabled)
            } else {
                ProgressView("Starting secure receiver…")
            }
            Button((model.progress?.activeRequests ?? 0) > 0 ? "Stop and end pairing" : "Done") {
                dismiss()
            }.keyboardShortcut(.cancelAction)
        }
        .padding(24).frame(width: 480)
        .onAppear { model.start(project: project) }
        .onChange(of: model.pairing, initial: true) { _, pairing in
            let first = pairing?.addresses.first ?? ""
            if first == address {
                updateCode()
            } else {
                address = first
            }
        }
        .onChange(of: address) { _, _ in updateCode() }
        .onDisappear { model.stop() }
    }

    private func updateCode() {
        code = try? model.pairing?.code(address: address)
        image = code.flatMap(qr)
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
