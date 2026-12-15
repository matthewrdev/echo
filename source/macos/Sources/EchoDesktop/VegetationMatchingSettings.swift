import SwiftUI

struct VegetationMatchingSettings: View {
    @Binding var settings: ProcessingSettings

    var body: some View {
        Toggle("Exclude vegetation from matching", isOn: $settings.excludeVegetationFromMatching)
            .settingsSearchTarget(.excludeVegetationFromMatching)
            .disabled(settings.semanticMode == .off)
        Text(
            "Skips confidently identified vegetation in automatic point matches, including the guided pass. "
                + "Uses the same optional segmentation model as depth and mesh."
        ).font(.caption).foregroundStyle(.secondary)
    }
}
