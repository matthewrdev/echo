import EchoMobile
import SceneKit
import SwiftUI

struct SavedRunComparisonView: View {
    let runs: [SavedDesktopReview]
    @State private var scenes: RunComparisonScenes?
    @State private var error: String?
    @State private var beforeID = ""
    @State private var afterID = ""

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                Picker("Before", selection: $beforeID) {
                    ForEach(runs) { Text($0.title + " · " + $0.review.runId.prefix(8)).tag($0.id) }
                }
                Picker("After", selection: $afterID) {
                    ForEach(runs) { Text($0.title + " · " + $0.review.runId.prefix(8)).tag($0.id) }
                }
                if let before = runs.first(where: { $0.id == beforeID }),
                    let after = runs.first(where: { $0.id == afterID })
                {
                    if let scenes {
                        HStack(spacing: 4) {
                            SceneView(
                                scene: scenes.before, pointOfView: scenes.camera,
                                options: [.allowsCameraControl, .autoenablesDefaultLighting])
                            SceneView(
                                scene: scenes.after, pointOfView: scenes.camera,
                                options: [.autoenablesDefaultLighting, .rendersContinuously])
                        }.frame(height: 340)
                            .accessibilityElement(children: .contain)
                            .accessibilityIdentifier("comparison-viewports")
                        Text(
                            "Drag the left model to control both views. Models are centered and scaled to fit independently; this is a visual comparison, not a geometric difference measurement."
                        )
                        .font(.caption).foregroundStyle(.secondary)
                    }
                    if let error { Text(error).foregroundStyle(.secondary) }
                    RunComparisonView(before: before.review, after: after.review)
                    NavigationLink("Inspect before quality report") { MobileQualityReportView(saved: before) }
                    NavigationLink("Inspect after quality report") { MobileQualityReportView(saved: after) }
                }
            }.padding()
        }.navigationTitle("Compare runs")
            .task(id: beforeID + afterID) {
                scenes = nil
                error = nil
                guard let before = runs.first(where: { $0.id == beforeID }),
                    let after = runs.first(where: { $0.id == afterID })
                else { return }
                do {
                    let beforeMesh = try await Task.detached { () -> MobileMesh? in
                        before.review.modelBytes > 0 ? try MobileMeshReader().read(before.modelURL) : nil
                    }.value
                    let afterMesh = try await Task.detached { () -> MobileMesh? in
                        after.review.modelBytes > 0 ? try MobileMeshReader().read(after.modelURL) : nil
                    }.value
                    try Task.checkCancellation()
                    scenes = try RunComparisonScenes(
                        before: before.review, beforeMesh: beforeMesh, after: after.review, afterMesh: afterMesh)
                } catch is CancellationError {} catch {
                    self.error = "Visual comparison unavailable: " + error.localizedDescription
                }
            }
            .onAppear {
                if beforeID.isEmpty { beforeID = runs.dropFirst().first?.id ?? runs.first?.id ?? "" }
                if afterID.isEmpty { afterID = runs.first?.id ?? "" }
            }
    }
}
