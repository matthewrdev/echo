import EchoMobile
import SwiftUI

struct MobileQualityReportView: View {
    let saved: SavedDesktopReview
    @State private var selected: URL?
    @State private var unavailable = false

    var body: some View {
        QualityReportView(review: saved.review) { id in
            if let photo = saved.review.photos.first(where: { $0.id == id }) {
                let url = saved.photoURL(photo)
                if FileManager.default.fileExists(atPath: url.path) { selected = url } else { unavailable = true }
            }
        }
        .navigationBarTitleDisplayMode(.inline)
        .alert("Photograph not saved locally", isPresented: $unavailable) {
            Button("OK", role: .cancel) {}
        } message: {
            Text("Import the original from your Mac or download the photograph with its desktop result.")
        }
        .sheet(isPresented: Binding(get: { selected != nil }, set: { if !$0 { selected = nil } })) {
            if let selected {
                NavigationStack { PhotoDetailView(url: selected).toolbar { Button("Done") { self.selected = nil } } }
            }
        }
    }
}
