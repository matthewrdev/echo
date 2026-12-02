import SwiftUI

struct FusionSettingsEditor: View {
    @Binding var settings: ProcessingSettings
    @Environment(\.settingsSearch) private var search

    var body: some View {
        Picker(
            selection: Binding(
                get: { FusionVoxelPreset(metres: settings.fusionVoxelSize) },
                set: { settings.fusionVoxelSize = $0.metres ?? 0.25 })
        ) {
            ForEach(FusionVoxelPreset.allCases) { preset in
                Text(preset.title).tag(preset)
            }
        } label: {
            ProcessingSettingLabel(
                title: "Target voxel size",
                warning: ProcessingTimeWarnings(settings: settings).message(for: .fusionVoxelSize))
        }
        .settingsSearchTarget(.fusionVoxelSize)
        if settings.fusionVoxelSize == 0 || search.matches(.fusionDetailMultiplier) {
            DecimalSettingSlider(
                title: "Fusion detail multiplier", value: $settings.fusionDetailMultiplier, range: 0.25...16,
                step: 0.25,
                processingTimeWarning: ProcessingTimeWarnings(settings: settings).message(for: .fusionDetailMultiplier)
            )
            .settingsSearchTarget(.fusionDetailMultiplier)
            .disabled(settings.fusionVoxelSize != 0)
        }
        if settings.fusionVoxelSize != 0 {
            HStack {
                ProcessingSettingLabel(
                    title: "Target voxel size (cm)",
                    warning: ProcessingTimeWarnings(settings: settings).message(for: .fusionVoxelSize))
                TextField(
                    "Target voxel size (cm)",
                    value: Binding(
                        get: { settings.fusionVoxelSize * 100 },
                        set: { settings.fusionVoxelSize = FusionVoxelPreset.clampedMetres(centimetres: $0) }),
                    format: .number.grouping(.never)
                ).textFieldStyle(.roundedBorder).frame(width: 120)
            }
            Text("Minimum: 2.5 cm").font(.caption).foregroundStyle(.secondary)
        }
        if settings.fusionVoxelSize == 0 {
            Text(
                "Auto balances image detail against processing time and available memory, with a minimum of 2.5 cm. Large scans may use coarser voxels to keep meshing manageable. Choose an explicit size when fine geometric detail is essential. The selected spacing is reported before integration."
            )
            .font(.caption).foregroundStyle(.secondary)
        }
        if settings.fusionVoxelSize != 0 || search.matches(.fusionAllowCoarserResolution) {
            Toggle("Allow coarser voxels if the budget is exceeded", isOn: $settings.fusionAllowCoarserResolution)
                .settingsSearchTarget(.fusionAllowCoarserResolution)
                .disabled(settings.fusionVoxelSize == 0)
            Text(
                settings.fusionAllowCoarserResolution
                    ? "Fusion may use larger voxels to fit the budget. Requested and actual sizes are reported."
                    : "Uses the exact target size. Smaller voxels capture more detail and require more processing and storage."
            ).font(.caption).foregroundStyle(.secondary)
        }
        MemoryBudgetPicker(title: "Fusion memory", megabytes: $settings.fusionMemoryBudgetMb, exponents: 6...18)
            .settingsSearchTarget(.fusionMemoryBudgetMb)
        Text(
            "Automatic allows 87.5% of the machine’s RAM, retaining system headroom. Memory grows as needed."
        )
        .font(.caption).foregroundStyle(.secondary)
    }
}
