import EchoMobile
import SwiftUI

struct DesktopProcessingView: View {
    let pairing: DesktopPairing
    let client: DesktopReviewClient
    let library: FileReviewLibrary
    @State private var status: DesktopProcessingStatus?
    @State private var message: String?
    @State private var busy = false
    @State private var selected: SavedDesktopReview?
    @State private var requestID = UUID().uuidString

    var body: some View {
        Form {
            Section(pairing.projectName) {
                Text(
                    "Uses all enabled photos and the saved processing settings on your Mac. Keep Receive from iPhone open on the same Wi-Fi."
                )
                if let status {
                    LabeledContent("Status", value: status.state.capitalized)
                    if !status.stage.isEmpty { LabeledContent("Stage", value: status.stage.capitalized) }
                    Text(status.message).font(.caption)
                }
                if status?.state == "running" {
                    ProgressView("Processing on Mac…")
                    Button("Cancel Mac run", role: .destructive) {
                        Task { await command("DELETE", jobID: status?.jobId) }
                    }.disabled(busy)
                } else {
                    Button("Start on Mac") {
                        Task { await command("POST", jobID: requestID) }
                    }.disabled(busy || status == nil)
                }
                if status?.state == "completed", let runID = status?.runId {
                    Button("Download result") { Task { await download(runID) } }.disabled(busy)
                }
                if let message { Text(message).foregroundStyle(.orange) }
                Button("Refresh status") { Task { await command("GET", jobID: nil) } }.disabled(busy)
            }
        }
        .navigationTitle("Process on Mac")
        .navigationDestination(item: $selected) { saved in
            DesktopReviewDetailView(saved: saved, client: client, reviewLibrary: library, pairing: pairing)
        }
        .task {
            while !Task.isCancelled {
                if !busy { await command("GET", jobID: nil) }
                do { try await Task.sleep(for: .seconds(3)) } catch { return }
            }
        }
    }

    private func command(_ method: String, jobID: String?) async {
        guard !busy else { return }
        busy = true
        defer { busy = false }
        do {
            let updated = try await client.processing(pairing: pairing, method: method, jobID: jobID)
            try Task.checkCancellation()
            status = updated
            if updated.jobId == requestID && updated.state != "running" { requestID = UUID().uuidString }
            message = nil
        } catch is CancellationError {
        } catch { message = error.localizedDescription }
    }

    private func download(_ runID: String) async {
        busy = true
        defer { busy = false }
        do {
            let review = try await client.review(run: runID, pairing: pairing)
            let saved = try library.save(review)
            if review.modelSha256 != nil {
                try await client.model(review: review, pairing: pairing, destination: saved.modelURL)
            }
            selected = saved
        } catch { message = error.localizedDescription }
    }
}
