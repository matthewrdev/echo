import EchoMobile
import SwiftUI

struct MobileAtlasView: View {
    let saved: SavedDesktopReview
    @State private var presentation: MobileAtlasPresentation?
    @State private var mode: TextureAtlasViewMode = .atlas
    @State private var displayedImage: UIImage?
    @State private var error: String?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                Picker("Atlas display", selection: $mode) {
                    ForEach(TextureAtlasViewMode.allCases, id: \.self) { mode in
                        Label(mode.rawValue, systemImage: mode.symbol).tag(mode)
                    }
                }
                .pickerStyle(.menu)
                .accessibilityIdentifier("texture.atlasMode")
                if let presentation {
                    if mode == .semantics, presentation.semantics == nil {
                        ContentUnavailableView(
                            "Semantic labels unavailable", systemImage: "tag",
                            description: Text("This saved mobile model does not contain per-triangle semantic labels."))
                    } else if let displayedImage {
                        AtlasZoomView(image: displayedImage)
                            .frame(height: 360)
                            .background(.black)
                            .clipShape(RoundedRectangle(cornerRadius: 8))
                        Text("Pinch to zoom; drag to inspect the atlas.").font(.caption).foregroundStyle(.secondary)
                    }
                    MobileAtlasStatisticsView(data: presentation, mode: mode)
                } else if let error {
                    ContentUnavailableView(
                        "Atlas analysis unavailable", systemImage: "exclamationmark.triangle", description: Text(error))
                    PhotoDetailView(url: StageArtifactView.path(.texture, in: saved)).frame(height: 360)
                } else {
                    ProgressView("Analysing texture atlas…")
                }
            }.padding()
        }
        .task(id: saved.id) {
            presentation = nil
            error = nil
            let saved = saved
            let task = Task.detached(priority: .userInitiated) { try MobileAtlasPresentation.load(saved) }
            do {
                let result = try await withTaskCancellationHandler {
                    try await task.value
                } onCancel: {
                    task.cancel()
                }
                try Task.checkCancellation()
                presentation = result
                displayedImage = result.image(for: mode)
            } catch is CancellationError {
            } catch { self.error = error.localizedDescription }
        }
        .onChange(of: mode) { _, value in displayedImage = presentation?.image(for: value) }
    }
}
