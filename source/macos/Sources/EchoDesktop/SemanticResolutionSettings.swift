import SwiftUI

struct SemanticResolutionSettings: View {
    @Binding var settings: ProcessingSettings

    var body: some View {
        Picker("Photo classification mode", selection: $settings.semanticMode) {
            Text("Off").tag(SemanticMode.off)
            Text("Single pass").tag(SemanticMode.singlePass)
            Text("Lightweight").tag(SemanticMode.lightweight)
            Text("Hybrid sky").tag(SemanticMode.hybrid)
            Text("Full").tag(SemanticMode.full)
        }
        .settingsSearchTarget(.semanticMode)
        Text(settings.semanticMode.explanation).font(.caption).foregroundStyle(.secondary)
        VStack(alignment: .leading, spacing: 6) {
            Text("Photo classification resolution")
            Picker("Photo classification resolution", selection: $settings.semanticResolutionDivisor) {
                Text("1,280 px").tag(0)
                Text("1:1 · Full").tag(1)
                Text("1:2 · Half").tag(2)
                Text("1:4 · Quarter").tag(4)
            }
            .settingsSearchTarget(.semanticResolutionDivisor)
            .pickerStyle(.segmented).labelsHidden()
        }
        .disabled(!settings.semanticMode.usesTiles)
        Text(
            "Size at which each photograph is classified into sky, vegetation and rock. Finer ratios separate shrubs from rock and follow cliff edges more closely, at the cost of processing time."
        )
        .font(.caption).foregroundStyle(.secondary)
    }
}
