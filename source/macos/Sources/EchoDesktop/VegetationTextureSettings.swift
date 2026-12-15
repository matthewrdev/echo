import SwiftUI

struct VegetationTextureSettings: View {
    @Binding var settings: ProcessingSettings
    @Environment(\.settingsSearch) private var search

    var body: some View {
        if settings.optimiseVegetation || search.matches(.vegetationTextureScale) {
            DecimalSettingSlider(
                title: "Vegetation texture scale", value: $settings.vegetationTextureScale, range: 0.25...1,
                step: 0.05,
                processingTimeWarning: ProcessingTimeWarnings(settings: settings).message(for: .vegetationTextureScale)
            )
            .settingsSearchTarget(.vegetationTextureScale)
            .disabled(settings.semanticMode == .off || !settings.optimiseVegetation)
            Text(
                "Defaults to 0.25, using about 6% as many texels per vegetation surface area before padding. Lower values reserve more space for rock. Comparing additional layouts can add processing time. Uncertain faces retain full quality."
            )
            .font(.caption).foregroundStyle(.secondary)
        }
    }
}
