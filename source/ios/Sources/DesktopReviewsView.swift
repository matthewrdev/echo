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
        .onAppear { reload() }
        .onChange(of: model.revision) { _, _ in reload() }
        .sheet(isPresented: $connect, onDismiss: reload) {
            DesktopDownloadsView(
                transfer: model.transfer, client: model.reviews, library: model.reviewLibrary, pairings: model.pairings)
        }
    }

    private func reload() {
        do { saved = try model.reviewLibrary.reviews() } catch { self.error = error.localizedDescription }
    }
}
