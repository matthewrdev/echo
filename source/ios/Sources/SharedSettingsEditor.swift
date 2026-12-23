import EchoMobile
import SwiftUI

struct SharedSettingsEditor: View {
    @Binding var settings: [String: SharedSetting]
    @State private var query = ""

    var body: some View {
        Form {
            Text("These values apply on the Mac. On-device processing has separate resource limits.")
                .font(.footnote).foregroundStyle(.secondary)
            ForEach(
                settings.keys.sorted().filter { query.isEmpty || label($0).localizedCaseInsensitiveContains(query) },
                id: \.self
            ) { key in
                switch settings[key] {
                case .flag(let value):
                    Toggle(label(key), isOn: Binding(get: { value }, set: { settings[key] = .flag($0) }))
                case .number(let value) where key == "meshBoundaryTrim":
                    Picker(
                        "Boundary trimming", selection: Binding(get: { value }, set: { settings[key] = .number($0) })
                    ) {
                        ForEach(BoundaryTrimMode.allCases, id: \.self) { mode in
                            Text(mode.title).tag(Double(mode.mobileCode))
                        }
                    }
                    if let mode = BoundaryTrimMode.allCases.first(where: { Double($0.mobileCode) == value }) {
                        Text(mode.explanation).font(.caption).foregroundStyle(.secondary)
                    }
                case .number(let value) where !choices(key).isEmpty:
                    let options = choices(key)
                    Picker(label(key), selection: Binding(get: { value }, set: { settings[key] = .number($0) })) {
                        ForEach(options.indices, id: \.self) { index in Text(options[index]).tag(Double(index)) }
                    }
                case .number(let value):
                    LabeledContent(label(key)) {
                        TextField(
                            label(key), value: Binding(get: { value }, set: { settings[key] = .number($0) }),
                            format: .number.precision(.fractionLength(0...10))
                        )
                        .multilineTextAlignment(.trailing)
                    }
                case .text(let text) where key == "depthBackend":
                    Picker(label(key), selection: Binding(get: { text }, set: { settings[key] = .text($0) })) {
                        ForEach(["auto", "cpu", "metal", "metal-validated"], id: \.self) { Text($0).tag($0) }
                    }
                case .text(let text): LabeledContent(label(key), value: text)
                default: EmptyView()
                }
            }
        }
        .navigationTitle("Mac settings")
        .searchable(text: $query)
    }

    private func choices(_ key: String) -> [String] {
        switch key {
        case "processingKind": return ["Model", "LOD"]
        case "semanticMode": return ["Full", "Off", "Single pass", "Lightweight", "Hybrid sky", "Optimised sky"]
        case "processingMemoryMode": return ["In memory", "Paged"]
        case "subjectDistanceMode": return ["Auto", "Manual", "Off"]
        case "computeBackend": return ["Auto", "CPU", "Metal"]
        case "fusionIslandMode", "meshIslandMode": return ["Off", "Small", "Main"]
        default: return []
        }
    }

    private func label(_ key: String) -> String {
        key.replacingOccurrences(of: "([a-z0-9])([A-Z])", with: "$1 $2", options: .regularExpression).capitalized
    }
}
