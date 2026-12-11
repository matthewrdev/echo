import EchoMobile
import SwiftUI

struct ReconstructionPerformanceView: View {
    let saved: SavedDesktopReview
    let library: FileReviewLibrary

    var body: some View {
        List {
            ReconstructionPerformanceContent(saved: saved, library: library)
        }
        .navigationTitle("Performance trace").navigationBarTitleDisplayMode(.inline)
    }
}
