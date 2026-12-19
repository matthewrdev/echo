import EchoMobile
import SceneKit
import SwiftUI

struct DesktopLivePreview: View {
    let client: DesktopReviewClient
    let pairing: DesktopPairing
    let job: String
    let run: String
    let stage: String
    @State private var scene: SCNScene?
    @State private var displayedStage: String?
    @State private var count = 0
    @State private var unavailable = false
    @Environment(\.scenePhase) private var phase

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            if let scene, let displayedStage {
                Text("\(displayedStage.capitalized) preview · \(count) sampled vertices").font(.caption)
                SceneView(
                    scene: scene, pointOfView: scene.rootNode.childNode(withName: "review-camera", recursively: false),
                    options: [.allowsCameraControl]
                )
                .id(displayedStage)
                .frame(height: 240)
                .clipShape(RoundedRectangle(cornerRadius: 12))
                .accessibilityLabel("Live Mac reconstruction preview")
            } else if !unavailable {
                Text("Preview appears after the Mac saves alignment, cloud or mesh results.").font(.caption)
            }
            if unavailable { Text("Preview unavailable. Echo will retry while the run is active.").font(.caption) }
        }
        .task(id: phase == .active ? stage : nil) {
            guard phase == .active, displayedStage != "mesh" else { return }
            while !Task.isCancelled {
                do {
                    let current = try await client.preview(job: job, run: run, pairing: pairing)
                    try Task.checkCancellation()
                    unavailable = false
                    if let next = current.completedStages?.last, next != displayedStage {
                        scene = try ReviewSceneFactory().make(review: current, mesh: nil, camerasVisible: false)
                        displayedStage = next
                        count = current.points.count
                    }
                    if displayedStage == "mesh" { return }
                } catch is CancellationError { return } catch {
                    guard !Task.isCancelled else { return }
                    unavailable = true
                }
                do { try await Task.sleep(for: .seconds(20)) } catch { return }
            }
        }
    }
}
