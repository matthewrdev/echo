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

    private func statistic(_ label: String, value: String, id: String) -> some View {
        LabeledContent(label, value: value)
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(label)
            .accessibilityValue(value)
            .accessibilityIdentifier(id)
    }

    var body: some View {
        NavigationStack {
            List {
                Section("Run") {
                    LabeledContent("Result", value: saved.title)
                    LabeledContent("Saved", value: saved.savedDate.formatted(date: .abbreviated, time: .shortened))
                    statistic(
                        "Photos",
                        value:
                            "\(saved.review.photos.filter(\.placed).count) / \(saved.review.photos.count) registered",
                        id: "registered-photos")
                    if let triangles = saved.review.triangleCount {
                        statistic("Triangles", value: triangles.formatted(), id: "model-triangles")
                    }
                    if let stages = saved.review.completedStages {
                        statistic("Completed stages", value: stages.count.formatted(), id: "completed-stages")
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
                            statistic("GPU stages", value: operations.joined(separator: ", "), id: "gpu-stages")
                        }
                        if let reuse = saved.review.reuse {
                            statistic("Alignment", value: reuse.alignment.capitalized, id: "alignment-reuse")
                            statistic("Reused features", value: reuse.featurePhotos.formatted(), id: "reused-features")
                            LabeledContent("Reused pairs", value: reuse.matchedPairs.formatted())
                            statistic("Reused depth maps", value: reuse.depthMaps.formatted(), id: "reused-depth-maps")
                        }
                    }
                    if let warnings = saved.review.warnings, !warnings.isEmpty {
                        DisclosureGroup("Processing notes") {
                            ForEach(warnings, id: \.self) { warning in
                                Text(warning)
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
