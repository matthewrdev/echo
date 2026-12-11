import EchoMobile
import SwiftUI

struct SavedRunDestination: View {
    let saved: SavedDesktopReview
    let client: DesktopReviewClient
    let reviewLibrary: FileReviewLibrary

    var body: some View {
        if saved.review.modelBytes == 0,
            let last = saved.review.completedStages?.last,
            let stage = MobilePipelineStage(rawValue: last), stage != .alignment,
            StageArtifactView.available(stage, in: saved)
        {
            RunStagesView(saved: saved, client: client, reviewLibrary: reviewLibrary)
        } else {
            DesktopReviewDetailView(saved: saved, client: client, reviewLibrary: reviewLibrary, pairing: nil)
        }
    }
}
