import EchoMobile
import SwiftUI

struct PhoneQualitySection: View {
    @Binding var settings: PhoneProcessingSettings
    let photoCount: Int

    var body: some View {
        DisclosureGroup {
            Button("Use recommended starting settings") {
                settings.applyPreset(photoCount > 75 ? "High" : photoCount > 40 ? "Medium" : "Low")
            }
            Button("Quick model") { settings.applyQuickModel() }
                .accessibilityIdentifier("quick-model-preset")
            ForEach(["Low", "Medium", "High", "Ultra"], id: \.self) { name in
                Button {
                    settings.applyPreset(name)
                } label: {
                    HStack {
                        Text("\(name) · up to \(PhoneProcessingSettings.preset(name).photoLimit) photos")
                        Spacer()
                        if settings.qualityName() == name { Image(systemName: "checkmark") }
                    }
                }
                .accessibilityIdentifier("processing-preset-\(name.lowercased())")
            }
        } label: {
            LabeledContent("Quality", value: settings.qualityName())
        }
    }
}
