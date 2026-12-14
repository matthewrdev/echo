import EchoMobile
import SwiftUI

struct ReviewInformationView: View {
    let saved: SavedDesktopReview
    let client: DesktopReviewClient
    let reviewLibrary: FileReviewLibrary
    let pairing: DesktopPairing?
    let modelAvailable: Bool
    @ObservedObject var profiler: ModelRenderingProfiler
    let startRecording: () -> Void
    @Environment(\.dismiss) private var dismiss

    // Earlier phone builds wrote this note even after a successful GPS fit.
    static func processingNote(_ warning: String, georeferenced: Bool) -> String {
        guard georeferenced,
            warning
                == "Phone preview: reduced images, estimated calibration, arbitrary scale. Use desktop processing for final results."
        else { return warning }
        return "On-device processing used reduced images and estimated camera calibration."
    }

    var body: some View {
        NavigationStack {
            List {
                Section("Run") {
                    LabeledContent("Result", value: saved.title)
                    LabeledContent("Saved", value: saved.savedDate.formatted(date: .abbreviated, time: .shortened))
                    LabeledContent(
                        "Photos",
                        value: "\(saved.review.photos.filter(\.placed).count) / \(saved.review.photos.count) registered"
                    )
                    if let triangles = saved.review.triangleCount {
                        LabeledContent("Triangles", value: triangles.formatted())
                    }
                    LabeledContent(
                        "Coordinates", value: saved.review.georeferenced ? "Georeferenced · metres" : "Local")
                }
                Section("Processing") {
                    NavigationLink("Reconstruction stages") {
                        RunStagesView(saved: saved, client: client, reviewLibrary: reviewLibrary)
                    }
                    DisclosureGroup("Processing metadata") {
                        LabeledContent("Run ID", value: saved.review.runId).textSelection(.enabled)
                        if let settings = saved.review.processingSettings {
                            LabeledContent("Image size", value: "\(settings.imageDimension) px")
                            LabeledContent("Depth size", value: "\(settings.depthWidth) px")
                            LabeledContent("Texture size", value: "\(settings.textureSize) px")
                        }
                        if let operations = saved.review.gpuOperations, !operations.isEmpty {
                            LabeledContent("GPU stages", value: operations.joined(separator: ", "))
                        }
                        if let reuse = saved.review.reuse {
                            LabeledContent("Reused features", value: reuse.featurePhotos.formatted())
                            LabeledContent("Reused pairs", value: reuse.matchedPairs.formatted())
                            LabeledContent("Reused depth maps", value: reuse.depthMaps.formatted())
                        }
                    }
                    if let warnings = saved.review.warnings, !warnings.isEmpty {
                        DisclosureGroup("Processing notes") {
                            ForEach(warnings, id: \.self) { warning in
                                Text(Self.processingNote(warning, georeferenced: saved.review.georeferenced))
                                    .font(.caption)
                            }
                        }
                    }
                    DisclosureGroup("Viewer diagnostics") {
                        RenderingPerformanceView(profiler: profiler, startRecording: startRecording)
                    }
                }
                if saved.review.georeferenced, saved.review.origin != nil {
                    Section("Map") {
                        ReviewMapView(saved: saved, inline: true).frame(height: 240)
                            .listRowInsets(EdgeInsets())
                    }
                }
                ReconstructionPerformanceContent(saved: saved, library: reviewLibrary)
            }
            .navigationTitle("Run information").navigationBarTitleDisplayMode(.inline)
            .toolbar { Button("Done") { dismiss() }.accessibilityIdentifier("close-run-information") }

        }
    }
}
