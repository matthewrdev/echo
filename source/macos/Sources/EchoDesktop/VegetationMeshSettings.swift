import SwiftUI

struct VegetationMeshSettings: View {
    @Binding var settings: ProcessingSettings
    @Environment(\.settingsSearch) private var search

    var body: some View {
        Toggle("Optimise vegetation", isOn: $settings.optimiseVegetation)
            .settingsSearchTarget(.optimiseVegetation)
            .disabled(settings.semanticMode == .off)
        Text(
            "Flattens small-scale vegetation relief into a coarse canopy and merges nearby foliage layers, keeping rock and uncertain boundaries fixed. With surface completion enabled, also fills supported vegetation gaps."
        )
        .font(.caption).foregroundStyle(.secondary)
        if settings.optimiseVegetation || search.matches(.vegetationMeshToleranceMultiplier) {
            DecimalSettingSlider(
                title: "Vegetation mesh tolerance multiplier",
                value: $settings.vegetationMeshToleranceMultiplier, range: 1...4, step: 0.25
            )
            .settingsSearchTarget(.vegetationMeshToleranceMultiplier)
            .disabled(settings.semanticMode == .off || !settings.optimiseVegetation)
            Text(
                "Sets the canopy scale relative to the existing vegetation triangles, with the scan voxel size as a minimum. Higher values produce a coarser canopy with fewer triangles. Rock and uncertain material boundaries keep their detail."
            )
            .font(.caption).foregroundStyle(.secondary)
        }
    }
}
