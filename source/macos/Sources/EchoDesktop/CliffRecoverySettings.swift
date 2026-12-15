import SwiftUI

struct CliffRecoverySettings: View {
    @Binding var settings: ProcessingSettings

    var body: some View {
        Toggle(isOn: $settings.recoverCliffDepth) {
            ProcessingSettingLabel(
                title: "Recover missing cliff detail",
                warning: ProcessingTimeWarnings(settings: settings).message(for: .recoverCliffDepth))
        }
        .settingsSearchTarget(.recoverCliffDepth)
        .disabled(settings.semanticMode == .off)
        Text(
            "Searches small rock gaps using finer photographs and additional views. Two independent depth estimates must agree. Existing samples stay fixed."
        )
        .font(.caption).foregroundStyle(.secondary)
    }
}
