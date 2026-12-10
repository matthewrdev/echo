import SwiftUI

struct TextureAtlasViewport: View {
    let data: TextureAtlasPresentation
    @Binding var mode: TextureAtlasViewMode
    @StateObject private var controller = CanvasViewportController()
    @State private var loadedSemantics: TextureAtlasSemantics?
    @State private var loadedIdentity: UUID?
    @State private var semanticError: String?
    private var semanticsAvailable: Bool { data.semantics != nil || data.semanticSource != nil }
    private var presentation: TextureAtlasPresentation {
        var result = data
        if loadedIdentity == data.id { result.semantics = loadedSemantics ?? data.semantics }
        return result
    }

    var body: some View {
        VStack(spacing: 8) {
            TextureAtlasStatisticsView(
                statistics: data.coverage.statistics, mode: mode, sampled: data.coverageIsSampled,
                semantics: presentation.semantics)
            HStack(spacing: 10) {
                Button(mode.rawValue, systemImage: mode.symbol) {
                    mode = mode.next(semanticsAvailable: semanticsAvailable)
                }
                .labelStyle(ViewerIconLabelStyle(selected: true)).buttonStyle(.plain)
                .help(mode.help(semanticsAvailable: semanticsAvailable))
                .accessibilityLabel("Texture atlas display")
                .accessibilityValue(mode.rawValue)
                .accessibilityHint("Show \(mode.next(semanticsAvailable: semanticsAvailable).rawValue)")
                .accessibilityIdentifier("texture.atlasMode")
                CanvasControls(controller: controller)
            }
            CanvasViewport(renderer: TextureAtlasCanvasRenderer(data: presentation, mode: mode), controller: controller)
                .clipShape(RoundedRectangle(cornerRadius: 8))
            if mode == .semantics, presentation.semantics == nil {
                if let semanticError {
                    Text(semanticError).foregroundStyle(.secondary)
                } else {
                    ProgressView("Loading semantic labels…")
                }
            }
        }
        .task(id: mode == .semantics ? data.id : nil) {
            guard mode == .semantics, let source = data.semanticSource else { return }
            semanticError = nil
            do {
                let value = try await source.load()
                try Task.checkCancellation()
                loadedSemantics = value
                loadedIdentity = data.id
                if value == nil { semanticError = "Semantic labels could not be matched to this atlas." }
            } catch is CancellationError {
            } catch {
                semanticError = error.localizedDescription
            }
        }
    }
}
