import EchoMobile
import SwiftUI
import VisionKit

struct DesktopDownloadsView: View {
    let transfer: DesktopTransferClient
    let client: DesktopReviewClient
    let library: FileReviewLibrary
    let pairings: any DesktopPairingStore
    @Environment(\.dismiss) private var dismiss
    @State private var code = ""
    @State private var pairing: DesktopPairing?
    @State private var runs: [DesktopRun] = []
    @State private var selected: SavedDesktopReview?
    @State private var scanning = false
    @State private var working = false
    @State private var message: String?
    @State private var operation: Task<Void, Never>?

    var body: some View {
        NavigationStack {
            List {
                Section {
                    Text("Open the project on your Mac and choose File → Receive from iPhone. Use the same Wi-Fi.")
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
                        Button("Connect") { connect() }.disabled(working || code.isEmpty)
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
                    ProgressView("Downloading…")
                    Button("Cancel download", role: .cancel) { operation?.cancel() }
                }
                if let message { Text(message) }
            }
            .navigationTitle("Get desktop results")
            .toolbar { Button("Done") { dismiss() } }
            .sheet(isPresented: $scanning) {
                NavigationStack {
                    PairingScannerView {
                        code = $0
                        scanning = false
                        connect()
                    }
                    .navigationTitle("Scan Mac pairing code")
                    .toolbar { Button("Cancel") { scanning = false } }
                }
            }
            .navigationDestination(item: $selected) { item in
                DesktopReviewDetailView(saved: item, client: client, reviewLibrary: library, pairing: pairing)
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
                _ = try await transfer.project(pairing: candidate)
                let available = try await client.runs(pairing: candidate)
                try Task.checkCancellation()
                try pairings.save(candidate)
                pairing = candidate
                runs = available
                code = ""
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
