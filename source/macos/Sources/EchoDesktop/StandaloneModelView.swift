import SwiftUI

struct StandaloneModelView: View {
    let url: URL
    let reader: StandaloneModelReading
    @StateObject private var controller = SceneViewportController()
    @State private var showGround = false
    @State private var presentation: ArtifactPresentation?
    @State private var error: String?

    var body: some View {
        Group {
            if let presentation {
                Artifact3DViewer(
                    presentation: presentation, openFeatures: { _ in }, controller: controller,
                    showGround: $showGround)
            } else if let error {
                ContentUnavailableView {
                    Label("Couldn’t open GLB", systemImage: "exclamationmark.triangle")
                } description: {
                    Text(error).textSelection(.enabled)
                }
            } else {
                ProgressView("Opening \(url.lastPathComponent)…")
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .task {
            do {
                let loaded = try await reader.load(url)
                try Task.checkCancellation()
                presentation = loaded
            } catch is CancellationError {
                return
            } catch {
                self.error = error.localizedDescription
            }
        }
    }
}
