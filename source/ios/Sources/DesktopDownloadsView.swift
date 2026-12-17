import EchoMobile
import SwiftUI

struct DesktopDownloadsView: View {
    let transfer: DesktopTransferClient
    let client: DesktopReviewClient
    let library: FileReviewLibrary
    let pairings: any DesktopPairingStore
    @Environment(\.dismiss) private var dismiss
    @State private var pending: DesktopPairing?
    @State private var pairing: DesktopPairing?
    @State private var runs: [DesktopRun] = []
    @State private var selected: SavedDesktopReview?
    @State private var working = false
    @State private var message: String?
    @State private var operation: Task<Void, Never>?

    var body: some View {
        NavigationStack {
            List {
                Section {
                    Text(
                        "Open the project on your Mac and choose File → Receive from iPhone. Use the same Wi-Fi or your iPhone hotspot."
                    )
                    if let pairing {
                        Label(pairing.projectName, systemImage: "laptopcomputer").font(.headline)
                        NavigationLink("Process on Mac") {
                            DesktopProcessingView(pairing: pairing, client: client, library: library)
                        }
                        Button("Refresh completed runs") { refresh(pairing) }.disabled(working)
                        Button("Pair another project") {
                            try? pairings.remove()
                            self.pairing = nil
                            runs = []
                            pending = nil
                        }.disabled(working)
                    } else {
                        PairingControls(candidate: $pending, message: $message, working: working, connect: connect)
                    }
                }
                if pairing != nil {
                    Section("Completed runs") {
                        if runs.isEmpty && !working {
                            Text("No completed runs. Finish processing on the Mac, then refresh.")
                        }
                        ForEach(runs) { run in
                            Button {
                                download(run)
                            } label: {
                                VStack(alignment: .leading) {
                                    Text("\(run.target.capitalized) · \(run.id.prefix(8))")
                                    Text(run.created).font(.caption).foregroundStyle(.secondary)
                                }
                            }.disabled(working)
                        }
                    }
                }
                if working {
                    ProgressView(pairing == nil ? "Connecting…" : "Downloading…")
                    Button("Cancel", role: .cancel) { operation?.cancel() }
                }
                if let message { Text(message) }
            }
            .navigationTitle("Get desktop results")
            .toolbar { Button("Done") { dismiss() } }
            .navigationDestination(item: $selected) { item in
                DesktopReviewDetailView(saved: item, client: client, reviewLibrary: library, pairing: pairing)
            }
            .onAppear {
                if pending == nil, pairing == nil, let remembered = try? pairings.load() {
                    pending = remembered
                    message =
                        "Saved connection to " + remembered.projectName
                        + ". Connect to verify it, or scan a new code if the Mac receiver restarted."
                }
            }
            .onDisappear { operation?.cancel() }
        }
    }

    private func connect(_ candidate: DesktopPairing) {
        guard !working else { return }
        working = true
        message = nil
        operation = Task {
            defer { working = false }
            do {
                let verified = try await transfer.connect(to: candidate)
                let available = try await client.runs(pairing: verified)
                try Task.checkCancellation()
                try pairings.save(verified)
                pairing = verified
                runs = available
                pending = nil
            } catch { message = error.localizedDescription }
        }
    }

    private func refresh(_ pairing: DesktopPairing) {
        working = true
        operation = Task {
            defer { working = false }
            do {
                runs = try await client.runs(pairing: pairing)
                message = nil
            } catch { message = error.localizedDescription }
        }
    }

    private func download(_ run: DesktopRun) {
        guard let pairing else { return }
        working = true
        message = nil
        operation = Task {
            defer { working = false }
            do {
                let review = try await client.review(run: run.id, pairing: pairing)
                try Task.checkCancellation()
                selected = try library.save(review)
            } catch { message = error.localizedDescription }
        }
    }
}
