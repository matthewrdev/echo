import SwiftUI

struct SemanticResolutionSettings: View {
    @Binding var settings: ProcessingSettings

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("Photo classification resolution")
            Picker("Photo classification resolution", selection: $settings.semanticResolutionDivisor) {
                Text("Legacy").tag(0)
                Text("1:1 · Full").tag(1)
                Text("1:2 · Half").tag(2)
                Text("1:4 · Quarter").tag(4)
            }
            .settingsSearchTarget(.semanticResolutionDivisor)
            .pickerStyle(.segmented).labelsHidden()
        }
        Text(
            "Size at which each photograph is classified into sky, vegetation and rock. Finer ratios separate shrubs from rock and follow cliff edges more closely, at the cost of processing time. Legacy classifies every photograph at a fixed 1,280 px."
        )
        .font(.caption).foregroundStyle(.secondary)
    }
}
