import SwiftUI

struct TextureAtlasViewport: View {
    let data: TextureAtlasPresentation
    @Binding var mode: TextureAtlasViewMode
    @StateObject private var controller = CanvasViewportController()

    var body: some View {
        VStack(spacing: 8) {
            TextureAtlasStatisticsView(
                statistics: data.coverage.statistics, mode: mode, sampled: data.coverageIsSampled)
            HStack(spacing: 10) {
                Button(mode.rawValue, systemImage: mode.symbol) { mode = mode.next }
                    .labelStyle(ViewerIconLabelStyle(selected: true)).buttonStyle(.plain)
                    .help(mode.help)
                    .accessibilityLabel("Texture atlas display")
                    .accessibilityValue(mode.rawValue)
                    .accessibilityHint("Show \(mode.next.rawValue)")
                    .accessibilityIdentifier("texture.atlasMode")
                CanvasControls(controller: controller)
            }
            CanvasViewport(renderer: TextureAtlasCanvasRenderer(data: data, mode: mode), controller: controller)
                .clipShape(RoundedRectangle(cornerRadius: 8))
        }
    }
}
