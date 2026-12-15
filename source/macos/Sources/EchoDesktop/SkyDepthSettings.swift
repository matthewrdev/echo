import SwiftUI

struct SkyDepthSettings: View {
    @Binding var settings: ProcessingSettings

    var body: some View {
        Toggle("Exclude sky from depth", isOn: $settings.depthSuppressSky)
            .settingsSearchTarget(.depthSuppressSky)
            .disabled(settings.semanticMode == .off)
        Text(
            "Removes confidently identified sky and clouds from depth maps, preserving uncertain skyline boundaries."
        ).font(.caption).foregroundStyle(.secondary)
    }
}
