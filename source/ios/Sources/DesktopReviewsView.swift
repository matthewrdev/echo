import EchoMobile
import SwiftUI

struct DesktopReviewsView: View {
    @ObservedObject var model: CaptureViewModel
    @State private var saved: [SavedDesktopReview] = []
    @State private var connect = false
    @State private var error: String?

    var body: some View {
        VStack(spacing: 0) {
            VStack(alignment: .leading, spacing: 8) {
                Button("Get desktop results", systemImage: "arrow.down.circle") { connect = true }
                Text(
                    "Phone previews, downloaded reviews and models stay on this device for offline viewing. Photo previews are saved as you open them."
                )
                .font(.caption).foregroundStyle(.secondary)
            }.padding()
            SavedResultGrid(
                runs: saved, client: model.reviews, reviewLibrary: model.reviewLibrary,
                canManage: model.canManageProjects,
                rename: { try model.renameResult($0, to: $1) },
                remove: { try model.removeResult($0, intermediatesOnly: $1) },
                chooseBanner: { try model.setProjectBanner($0) }, showProjectName: true,
                canChooseBanner: { model.project(for: $0) != nil })
            if let error { Text(error).foregroundStyle(.red) }
        }
        .navigationTitle("Saved results")
        .task(id: model.revision) { await reload() }
        .sheet(isPresented: $connect, onDismiss: refreshLibrary) {
            DesktopDownloadsView(
                transfer: model.transfer, client: model.reviews, library: model.reviewLibrary, pairings: model.pairings)
        }
    }

    private func refreshLibrary() { model.revision += 1 }

    private func reload() async {
        do { saved = try await model.savedReviews() } catch {
            if !Task.isCancelled { self.error = error.localizedDescription }
        }
    }
}
