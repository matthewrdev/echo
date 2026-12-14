import EchoDensity
import SwiftUI

struct ReviewDensityOverlay: View {
    let density: ReviewDensity
    let scale: TexelDensityScale?
    let unit: TexelDensityUnit
    let selected: Int?
    let loading: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Text("Texel density").bold()
            if loading {
                ProgressView("Updating colours…")
            } else if let scale {
                TexelDensityLegend(scale: scale, metric: density.metric, unit: unit)
            }
            Text("Average  \(reading(density.values.average))")
            if let selected, density.values.perFace.indices.contains(selected) {
                Text("Here  \(reading(density.values.perFace[selected]))")
            } else {
                Text("Tap the surface to inspect").foregroundStyle(.secondary)
            }
            if !density.metric { Text("Model scale unknown").foregroundStyle(.secondary) }
        }
        .font(.caption.monospacedDigit())
        .frame(maxWidth: 270, alignment: .leading)
        .padding(10).background(.regularMaterial, in: RoundedRectangle(cornerRadius: 12))
        .padding(.trailing, 74).padding(8).allowsHitTesting(false)
    }

    private func reading(_ value: Double) -> String {
        guard value.isFinite else { return "Unavailable" }
        let number = density.metric ? unit.convert(value) : value
        return number.formatted(.number.precision(.significantDigits(3))) + " "
            + (density.metric ? unit.rawValue : "texels/unit")
    }
}
