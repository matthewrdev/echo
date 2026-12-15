import SwiftUI

struct SkyTextureSettings: View {
    @Binding var settings: ProcessingSettings
    @Environment(\.settingsSearch) private var search

    var body: some View {
        Toggle("Reduce sky colour bleed", isOn: $settings.textureSuppressSky)
            .settingsSearchTarget(.textureSuppressSky)
            .disabled(settings.semanticMode == .off)
        if settings.textureSuppressSky || search.matches(.textureSkyMarginPixels) {
            IntegerSettingSlider(
                title: "Skyline safety margin (source px)", value: $settings.textureSkyMarginPixels,
                range: 1...64
            )
            .settingsSearchTarget(.textureSkyMarginPixels)
            .disabled(settings.semanticMode == .off || !settings.textureSuppressSky)
        }
        Text(
            "Detects smooth sky-coloured regions touching the top of a photo, then samples slightly inside the foreground near that edge. Start with 8 px. Larger margins can soften edge detail. Pale objects can be mistaken for sky and large projection errors need a geometry fix. Only Texture and Export are rebuilt."
        ).font(.caption).foregroundStyle(.secondary)
    }
}
