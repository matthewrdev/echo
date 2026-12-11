import EchoMobile
import SwiftUI
import VisionKit

struct TransferView: View {
    let client: DesktopTransferClient
    let reviews: DesktopReviewClient
    let reviewLibrary: FileReviewLibrary
    let project: CaptureProject
    let photos: [URL]
    let pairings: any DesktopPairingStore
    @Environment(\.dismiss) private var dismiss
    @State private var code = ""
    @State private var pairing: DesktopPairing?
    @State private var scanning = false
    @State private var working = false
    @State private var sent = 0
    @State private var message: String?
    @State private var operation: Task<Void, Never>?

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    Text(
                        "On your Mac, open the destination Echo project and choose File → Receive from iPhone. Keep both devices on the same Wi-Fi."
                    )
                    if let pairing {
                        Label(pairing.projectName, systemImage: "laptopcomputer").font(.headline)
                        Text("\(photos.count) photos will be added to this desktop project as a new capture set.")
                        NavigationLink("Process on Mac & get result") {
                            DesktopProcessingView(pairing: pairing, client: reviews, library: reviewLibrary)
                        }.disabled(working)
                        Button("Send photos") { send(pairing) }.disabled(working)
                        Button("Pair a different project") {
                            try? pairings.remove()
                            self.pairing = nil
                            code = ""
                        }.disabled(working)
                    } else {
                        if DataScannerViewController.isSupported && DataScannerViewController.isAvailable {
                            Button("Scan pairing QR code", systemImage: "qrcode.viewfinder") { scanning = true }
                                .disabled(working)
                        }
                        TextField("Or paste the pairing code", text: $code, axis: .vertical)
                            .lineLimit(2...4).textInputAutocapitalization(.never).autocorrectionDisabled()
                            .privacySensitive()
                        Button("Connect") { connect() }.disabled(code.isEmpty || working)
                    }
                }
                if working {
                    Section {
                        ProgressView(value: Double(sent), total: Double(max(photos.count, 1)))
                        Text(pairing == nil ? "Connecting…" : "Confirmed \(sent) of \(photos.count) photos")
                        Button("Stop", role: .cancel) { operation?.cancel() }
                    }
                }
                if let message { Section { Text(message).textSelection(.enabled) } }
                Section {
                    Text(
                        "Originals remain on this device. If Wi-Fi drops, send again: desktop skips photographs it already imported. Choose Process on Mac after transferring to start and monitor reconstruction."
                    )
                    .foregroundStyle(.secondary)
                }
            }
            .navigationTitle("Send to Mac")
            .toolbar { Button("Done") { dismiss() } }
            .sheet(isPresented: $scanning) {
                NavigationStack {
                    PairingScannerView { value in
                        code = value
                        scanning = false
                        connect()
                    }
                    .navigationTitle("Scan the code on your Mac")
                    .toolbar { Button("Cancel") { scanning = false } }
                }
            }
            .onAppear {
                if code.isEmpty, pairing == nil, let remembered = try? pairings.load() {
                    code = (try? remembered.encoded()) ?? ""
                    message =
                        "Saved connection to " + remembered.projectName
                        + ". Connect to verify it, or scan a new code if the Mac receiver restarted."
                }
            }
            .onDisappear { operation?.cancel() }
        }
    }

    private func connect() {
        working = true
        message = nil
        operation = Task {
            defer { working = false }
            do {
                let candidate = try JSONDecoder().decode(DesktopPairing.self, from: Data(code.utf8))
                _ = try candidate.validatedURL()
                _ = try await client.project(pairing: candidate)
                try Task.checkCancellation()
                try pairings.save(candidate)
                pairing = candidate
                code = ""
            } catch {
                message = "Could not connect. Keep the receiver open on the same Wi-Fi. \(error.localizedDescription)"
            }
        }
    }

    private func send(_ pairing: DesktopPairing) {
        working = true
        sent = 0
        message = nil
        operation = Task {
            defer { working = false }
            do {
                for photo in photos {
                    try Task.checkCancellation()
                    _ = try await client.upload(
                        file: photo, captureSet: "\(project.name.prefix(55)) · \(project.id.uuidString.prefix(8))",
                        pairing: pairing)
                    sent += 1
                }
                message =
                    "All \(sent) photos are saved in \(pairing.projectName) on your Mac. You can now process them in Echo desktop."
            } catch {
                message = "\(sent) photos confirmed. You can safely send again. \(error.localizedDescription)"
            }
        }
    }
}
