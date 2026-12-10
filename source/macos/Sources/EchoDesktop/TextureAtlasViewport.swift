import SwiftUI

struct TextureAtlasViewport: View {
    let data: TextureAtlasPresentation
    @Binding var mode: TextureAtlasViewMode
    @StateObject private var controller = CanvasViewportController()
    private var semanticsAvailable: Bool { data.semantics != nil }

    var body: some View {
        VStack(spacing: 8) {
            TextureAtlasStatisticsView(
                statistics: data.coverage.statistics, mode: mode, sampled: data.coverageIsSampled,
                semantics: data.semantics)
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
            CanvasViewport(renderer: TextureAtlasCanvasRenderer(data: data, mode: mode), controller: controller)
                .clipShape(RoundedRectangle(cornerRadius: 8))
        }
    }
}
