import EchoMobile
import SwiftUI

struct PhoneQualitySection: View {
    @Binding var settings: PhoneProcessingSettings
    var body: some View {
        Section("Global quality · \(settings.qualityName())") {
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
        }
    }
}
