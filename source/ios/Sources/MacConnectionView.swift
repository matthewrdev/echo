import EchoMobile
import SwiftUI
import VisionKit

struct MacConnectionView<Connected: View>: View {
    let client: DesktopTransferClient
    let pairings: any DesktopPairingStore
    let linkedProjectID: String?
    var syncProjectName: String? = nil
    @ViewBuilder let connected: (DesktopPairing) -> Connected
    @State private var code = ""
    @State private var pairing: DesktopPairing?
    @State private var scanning = false
    @State private var working = false
    @State private var message: String?
    @State private var operation: Task<Void, Never>?

    var body: some View {
        Group {
            if let pairing {
                connected(pairing)
                    .toolbar {
                        Button("Pair a different project", systemImage: "arrow.triangle.2.circlepath") {
                            try? pairings.remove()
                            self.pairing = nil
                            message = nil
                            code = ""
                        }
                    }
            } else {
                Form {
                    Section {
                        if let syncProjectName {
                            Label(syncProjectName, systemImage: "iphone").font(.headline)
                        }
                        Text(
                            "On your Mac, select Import from iPhone in New Project, or open an existing project and choose Images → + → Receive from iPhone. Keep both devices on the same Wi-Fi."
                        )
                        if DataScannerViewController.isSupported && DataScannerViewController.isAvailable {
                            Button("Scan pairing QR code", systemImage: "qrcode.viewfinder") { scanning = true }
                                .disabled(working)
                        }
                        TextField("Or paste the pairing code", text: $code, axis: .vertical)
                            .lineLimit(2...4).textInputAutocapitalization(.never).autocorrectionDisabled()
                            .privacySensitive()
                        Button("Connect") { connect() }.disabled(code.isEmpty || working)
                    }
                    if working {
                        Section {
                            ProgressView("Connecting…")
                            Button("Stop", role: .cancel) { operation?.cancel() }
                        }
                    }
                    if let message { Section { Text(message).textSelection(.enabled) } }
                }
            }
        }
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
            if code.isEmpty, pairing == nil, let linkedProjectID, let remembered = try? pairings.load(),
                remembered.matches(linkedProjectID: linkedProjectID)
            {
                code = (try? remembered.encoded()) ?? ""
                message =
                    "Saved connection to " + remembered.projectName
                    + ". Connect to verify it, or scan a new code if the Mac receiver restarted."
            }
        }
        .onDisappear { operation?.cancel() }
    }

    private func connect() {
        working = true
        message = nil
        operation = Task {
            defer { working = false }
            do {
                let candidate = try JSONDecoder().decode(DesktopPairing.self, from: Data(code.utf8))
                _ = try candidate.validatedURL()
                if syncProjectName != nil, let linkedProjectID, !candidate.matches(linkedProjectID: linkedProjectID) {
                    message = "This code is for \(candidate.projectName). Scan the linked Mac project’s code."
                    return
                }
                let remote = try await client.project(pairing: candidate)
                guard remote.id == candidate.projectId else {
                    message = "The Mac project changed. Scan its current QR code."
                    return
                }
                try Task.checkCancellation()
                try pairings.save(candidate)
                pairing = candidate
                code = ""
            } catch {
                message = "Could not connect. Keep the receiver open on the same Wi-Fi. \(error.localizedDescription)"
            }
        }
    }

}
