import SwiftUI

struct PhotoTrimmingControls: View {
    @Binding var options: PhotoTrimmingOptions
    @State private var overridesExpanded = false
    @Environment(\.settingsSearch) private var search

    private var matchingOverride: Bool {
        ["trimmingGPS", "trimmingAltitude", "trimmingFrustum"].contains(search.focusedKey ?? "")
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Picker(
                "Trimming strength",
                selection: Binding(
                    get: { options.preset },
                    set: { if let preset = $0 { options = preset.options } }
                )
            ) {
                ForEach(PhotoTrimmingPreset.allCases) { preset in
                    Text(preset.rawValue).tag(Optional(preset))
                }
                if options.preset == nil { Text("Custom").tag(nil as PhotoTrimmingPreset?) }
            }
            .pickerStyle(.segmented)
            .help("Choose a baseline, then adjust likeness or overrides. Preview before applying; originals are kept.")
            if options.reduceOverlap || matchingOverride {
                control(
                    "Capture likeness", value: $options.minimumCaptureLikenessPercent, range: 50...99,
                    id: "captureLikeness")
                DisclosureGroup("Overrides", isExpanded: $overridesExpanded) {
                    VStack(alignment: .leading, spacing: 12) {
                        control("GPS difference", value: $options.horizontalPercent, range: 0.1...25, id: "trimmingGPS")
                        control(
                            "Altitude difference", value: $options.altitudePercent, range: 0.1...25,
                            id: "trimmingAltitude")
                        control(
                            "Frustum likeness", value: $options.minimumOverlapPercent, range: 60...99,
                            id: "trimmingFrustum")
                    }.padding(.top, 8)
                }

            }
        }
        .onChange(of: search.focusedKey, initial: true) { _, _ in
            if matchingOverride { overridesExpanded = true }
        }
    }

    private func help(for id: String) -> String {
        switch id {
        case "trimmingGPS":
            return "Maximum horizontal separation as a percentage of flight span. Higher values allow more trimming."
        case "trimmingAltitude":
            return "Maximum altitude difference as a percentage of flight span. Higher values allow more trimming."
        case "trimmingFrustum":
            return
                "Minimum estimated view overlap. Lower values allow more trimming. Range is estimated from flight span."
        default:
            return
                "Combined GPS, altitude and frustum likeness. Higher values keep more photos. Image agreement is also required."
        }
    }

    private func control(_ title: String, value: Binding<Double>, range: ClosedRange<Double>, id: String) -> some View {
        HStack {
            Text(title).frame(width: 285, alignment: .leading)
            Slider(value: value, in: range).accessibilityLabel(title)
            TextField(title, value: value, format: .number.precision(.fractionLength(1)))
                .textFieldStyle(.roundedBorder).frame(width: 65)
            Text("%").foregroundStyle(.secondary)
        }
        .modifier(SettingsSearchTarget(targetID: id))
        .help(help(for: id))
    }
}
