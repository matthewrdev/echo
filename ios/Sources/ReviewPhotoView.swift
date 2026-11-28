import EchoMobile
import SwiftUI

struct ReviewPhotoView: View {
    let saved: SavedDesktopReview
    let photo: DesktopPhoto
    let client: DesktopReviewClient
    let pairing: DesktopPairing?
    @Environment(\.dismiss) private var dismiss
    @State private var available = false
    @State private var message: String?

    var body: some View {
        NavigationStack {
            VStack {
                if available {
                    PhotoDetailView(url: saved.photoURL(photo))
                } else if let message {
                    ContentUnavailableView("Preview unavailable", systemImage: "photo", description: Text(message))
                } else {
                    ProgressView("Loading photo preview…")
                }
                Text(photo.name).font(.headline).padding(.horizontal)
                Text(photo.placed ? "Registered in this reconstruction" : "No camera pose in this reconstruction")
                    .font(.caption).foregroundStyle(.secondary).padding(.bottom)
            }
            .navigationTitle("Source photograph")
            .toolbar { Button("Done") { dismiss() }.accessibilityIdentifier("close-review-photo") }
            .task {
                let path = saved.photoURL(photo)
                if FileManager.default.fileExists(atPath: path.path) {
                    available = true
                    return
                }
                guard let pairing else {
                    message =
                        "This photo preview has not been downloaded. Connect through Get desktop results and open the photograph to save it offline."
                    return
                }
                do {
                    let data = try await client.thumbnail(run: saved.review.runId, photo: photo.id, pairing: pairing)
                    try Task.checkCancellation()
                    try data.write(to: path, options: [.atomic, .completeFileProtectionUnlessOpen])
                    available = true
                } catch { message = error.localizedDescription }
            }
        }
    }
}
