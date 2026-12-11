import EchoMobile
import SwiftUI

struct PhotoSubsetControls: View {
    @Binding var settings: PhotoSubsetSettings
    let limit: Int

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Sample a photo subset").font(.headline)
            Picker("Sampling method", selection: $settings.method) {
                ForEach(PhotoSubsetMethod.allCases) { method in Text(method.rawValue).tag(method) }
            }.pickerStyle(.segmented).accessibilityIdentifier("photo-subset-method")
            Stepper("Target: up to \(settings.targetCount) photos", value: $settings.targetCount, in: 3...max(3, limit))
                .accessibilityIdentifier("photo-subset-count")
            if settings.method == .likeness {
                Picker(
                    "Trimming strength",
                    selection: Binding(
                        get: { settings.likeness.strength }, set: { settings.likeness.apply($0) })
                ) {
                    ForEach(["Conservative", "Balanced", "Aggressive"], id: \.self) { Text($0).tag($0) }
                    if settings.likeness.strength == "Custom" { Text("Custom").tag("Custom") }
                }.accessibilityIdentifier("photo-subset-strength")
                percent("Capture likeness", value: $settings.likeness.minimumCaptureLikenessPercent, range: 50...99)
                Text(
                    "Higher likeness keeps more photos. The sharpest matching view is kept; image agreement is required."
                )
                .font(.caption).foregroundStyle(.secondary)
                DisclosureGroup("GPS and view-overlap overrides") {
                    percent("GPS difference", value: $settings.likeness.horizontalPercent, range: 0.1...25)
                    percent("Altitude difference", value: $settings.likeness.altitudePercent, range: 0.1...25)
                    percent("Frustum likeness", value: $settings.likeness.minimumOverlapPercent, range: 60...99)
                    Text(
                        "GPS and altitude differences are relative to the flight span. Without reliable capture pose, only near-identical images are trimmed."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                }
            } else {
                Text(
                    settings.method == .coverage
                        ? "Prefer spread-out camera positions and viewing directions. Photos without GPS are sampled across capture order."
                        : "Choose regularly spaced photos across capture order, keeping the first and last."
                )
                .font(.caption).foregroundStyle(.secondary)
            }
        }
    }

    private func percent(_ title: String, value: Binding<Double>, range: ClosedRange<Double>) -> some View {
        VStack(alignment: .leading) {
            HStack {
                Text(title)
                Spacer()
                Text("\(value.wrappedValue.formatted(.number.precision(.fractionLength(1))))%")
                    .monospacedDigit().foregroundStyle(.secondary)
            }
            Slider(value: value, in: range).accessibilityLabel(title)
        }
    }
}
