import SwiftUI

struct ViewSearchDistanceSetting: View {
    @Binding var distance: Double
    @State private var customDistance: Double = 500

    private var automatic: Binding<Bool> {
        Binding(
            get: { distance == 0 },
            set: { enabled in
                if enabled {
                    customDistance = distance
                    distance = 0
                } else {
                    distance = max(1, customDistance)
                }
            })
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Picker("View search distance", selection: automatic) {
                Text("Auto").tag(true)
                Text("Custom").tag(false)
            }
            .pickerStyle(.segmented)
            .accessibilityIdentifier("matching.viewSearchDistance.mode")
            if distance == 0 {
                Text(
                    "Estimates the distance from GPS capture spread and field of view. Uses 500 m when there is insufficient metadata."
                )
                .font(.caption).foregroundStyle(.secondary)
            } else {
                DecimalSettingSlider(
                    title: "View search distance (m)", value: $distance,
                    range: 1...5000, step: 1)
            }
        }
    }
}
