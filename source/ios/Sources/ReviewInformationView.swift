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
    @State private var unplacedOnly = false
    @State private var selected: DesktopPhoto?

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    ProjectRunRow(saved: saved)
                    NavigationLink("Reconstruction stages") {
                        RunStagesView(saved: saved, client: client, reviewLibrary: reviewLibrary)
                    }
                    NavigationLink("Performance trace") {
                        ReconstructionPerformanceView(saved: saved, library: reviewLibrary)
                    }.accessibilityIdentifier("reconstruction-performance")
                    Text("\(saved.review.cameras.count) cameras · \(saved.review.points.count) preview points")
                        .font(.headline)
                        .accessibilityIdentifier("review-summary")
                    if let reuse = saved.review.reuse {
                        Text(
                            "Alignment \(reuse.alignment) · reused \(reuse.featurePhotos) feature sets, \(reuse.matchedPairs) pairs and \(reuse.depthMaps) depth maps"
                        )
                        .font(.caption).accessibilityIdentifier("processing-reuse-summary")
                    }
                    if let operations = saved.review.gpuOperations {
                        Text(
                            operations.isEmpty
                                ? "Processed on CPU" : "Metal GPU · " + operations.joined(separator: ", ")
                        )
                        .font(.caption).accessibilityIdentifier("processing-backends")
                        if !operations.isEmpty, let milliseconds = saved.review.gpuMilliseconds {
                            Text(String(format: "%.2f seconds of GPU execution", milliseconds / 1000))
                                .font(.caption).foregroundStyle(.secondary)
                        }
                    }
                    if let triangles = saved.review.triangleCount, triangles > 0 {
                        Text(
                            "\(triangles) textured triangles · \(saved.review.completedStages?.count ?? 0) completed stages"
                        )
                        .font(.headline).accessibilityIdentifier("model-summary")
                        ShareLink("Share GLB model", item: saved.modelURL).disabled(!modelAvailable)
                    }
                    Text(
                        saved.review.georeferenced
                            ? saved.review.frame : "Local reconstruction coordinates · scale may be arbitrary"
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    ForEach(saved.review.warnings ?? [], id: \.self) { warning in
                        Text(warning).font(.caption).foregroundStyle(.secondary)
                    }
                    Text(
                        "Drag to orbit, use two fingers to pan, and pinch to zoom. Tap a camera or photo to inspect it."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    DisclosureGroup("Viewer diagnostics") {
                        RenderingPerformanceView(profiler: profiler, startRecording: startRecording)
                    }
                    Text("Mobile models: up to 100 MB and 500,000 triangles.")
                        .font(.caption).foregroundStyle(.secondary)
                    Toggle(
                        "Only unregistered photos (\(saved.review.photos.filter { !$0.placed }.count))",
                        isOn: $unplacedOnly
                    )
                    LazyVStack(alignment: .leading, spacing: 0) {
                        ForEach(saved.review.photos.filter { !unplacedOnly || !$0.placed }) { photo in
                            Button {
                                selected = photo
                            } label: {
                                HStack {
                                    Image(systemName: photo.placed ? "camera" : "exclamationmark.circle")
                                        .foregroundStyle(photo.placed ? .blue : .orange)
                                    Text(photo.name).lineLimit(1)
                                    Spacer()
                                    Text(photo.placed ? "Registered" : "Unregistered").font(.caption)
                                }.padding(.vertical, 12)
                            }
                            Divider()
                        }
                    }
                }.padding()
            }
            .navigationTitle("Run information").navigationBarTitleDisplayMode(.inline)
            .toolbar { Button("Done") { dismiss() }.accessibilityIdentifier("close-run-information") }
            .sheet(item: $selected) { photo in
                ReviewPhotoView(saved: saved, photo: photo, client: client, pairing: pairing)
            }
        }
    }
}
