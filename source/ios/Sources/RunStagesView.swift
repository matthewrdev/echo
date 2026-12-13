import EchoMobile
import SwiftUI

struct RunStagesView: View {
    let saved: SavedDesktopReview
    let client: DesktopReviewClient
    let reviewLibrary: FileReviewLibrary
    var body: some View {
        List {
            Section {
                ProjectRunRow(saved: saved)
                if saved.review.modelBytes > 0 {
                    NavigationLink("View textured model") {
                        DesktopReviewDetailView(
                            saved: saved, client: client, reviewLibrary: reviewLibrary, pairing: nil)
                    }
                }
            }
            NavigationLink("Flight plan vs actual") { FlightComparisonView(review: saved.review) }
            NavigationLink("Performance trace") {
                ReconstructionPerformanceView(saved: saved, library: reviewLibrary)
            }.accessibilityIdentifier("reconstruction-performance")
            Section("Reconstruction stages") {
                ForEach(MobilePipelineStage.allCases) { stage in
                    if StageArtifactView.available(stage, in: saved) {
                        NavigationLink {
                            StageArtifactView(stage: stage, saved: saved, client: client, reviewLibrary: reviewLibrary)
                        } label: {
                            Label(stage.title, systemImage: stage.symbol)
                        }
                    } else {
                        Label(stage.title + " · not saved", systemImage: stage.symbol).foregroundStyle(.secondary)
                    }
                }
            }
            if saved.review.modelBytes > 0 {
                NavigationLink("Share GLB model") {
                    ModelExportView(saved: saved, library: reviewLibrary)
                }
            }
        }.navigationTitle(saved.title)
    }
}
