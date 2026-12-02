import SwiftUI

struct TexturePackingSettings: View {
    @Binding var settings: ProcessingSettings

    private var atlasSize: Int {
        settings.processingKind == .lod ? min(settings.lodTextureSize, 4096) : settings.textureSize
    }

    private var gridSize: Int {
        settings.texturePackingDivisor == 0
            ? min(atlasSize, 2048) : atlasSize / settings.texturePackingDivisor
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            ProcessingSettingLabel(
                title: "Packing resolution",
                warning: ProcessingTimeWarnings(settings: settings).message(for: .texturePackingDivisor))
            Picker("Packing resolution", selection: $settings.texturePackingDivisor) {
                Text("Automatic").tag(0)
                Text("1:1 · Full").tag(1)
                Text("1:2 · Half").tag(2)
                Text("1:4 · Quarter").tag(4)
            }
            .settingsSearchTarget(.texturePackingDivisor)
            .pickerStyle(.segmented).labelsHidden()
        }
        Text("\(gridSize.formatted()) × \(gridSize.formatted()) packing grid for a \(atlasSize.formatted()) px atlas.")
            .font(.caption).monospacedDigit()
        Text(
            "Finer grids can fit islands more precisely, at the cost of processing time and memory. Atlas output size stays the same. Automatic uses a grid up to 2,048 px. Scene graph tiles apply the ratio to their own atlas sizes."
        )
        .font(.caption).foregroundStyle(.secondary)
    }
}
