import EchoMobile
import SwiftUI

struct MacConnectionView<Connected: View>: View {
    let client: DesktopTransferClient
    let pairings: any DesktopPairingStore
    let linkedProjectID: String?
    var syncProjectName: String? = nil
    @ViewBuilder let connected: (DesktopPairing) -> Connected
    @State private var pending: DesktopPairing?
    @State private var pairing: DesktopPairing?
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
                            pending = nil
                        }
                    }
            } else {
                Form {
                    Section {
                        if let syncProjectName {
                            Label(syncProjectName, systemImage: "iphone").font(.headline)
                        }
                        Text(
                            "On your Mac, select Import from iPhone in New Project, or open an existing project and choose Images → + → Receive from iPhone. Join the same Wi-Fi or connect the Mac to your iPhone hotspot."
                        )
                        PairingControls(candidate: $pending, message: $message, working: working, connect: connect)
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
        .onAppear {
            if pending == nil, pairing == nil, let linkedProjectID, let remembered = try? pairings.load(),
                remembered.matches(linkedProjectID: linkedProjectID)
            {
                pending = remembered
                message =
                    "Saved connection to " + remembered.projectName
                    + ". Connect to verify it, or scan a new code if the Mac receiver restarted."
            }
        }
        .onDisappear { operation?.cancel() }
    }

    private func connect(_ candidate: DesktopPairing) {
        guard !working else { return }
        working = true
        message = nil
        operation = Task {
            defer { working = false }
            do {
                _ = try candidate.validatedURL()
                if syncProjectName != nil, let linkedProjectID, !candidate.matches(linkedProjectID: linkedProjectID) {
                    message = "This code is for \(candidate.projectName). Scan the linked Mac project’s code."
                    return
                }
                let verified = try await client.connect(to: candidate)
                try Task.checkCancellation()
                try pairings.save(verified)
                pairing = verified
                pending = nil
            } catch {
                message = Task.isCancelled ? "Connection cancelled." : error.localizedDescription
            }
        }
    }

}
