import SwiftUI

struct SemanticSampleReadout: View {
    let sample: SemanticSample

    private func percent(_ value: Double) -> String {
        value.formatted(.percent.precision(.fractionLength(0)))
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text("\(sample.label.rawValue) · \(percent(sample.confidence))").fontWeight(.semibold)
            Text(
                "Vegetation \(percent(sample.vegetation)) · Rock \(percent(sample.rock)) · Sky \(percent(sample.sky)) · Other \(percent(sample.other))"
            )
            Text("Semantic cell \(sample.cellX), \(sample.cellY)").foregroundStyle(.secondary)
        }
        .font(.caption).monospacedDigit()
        .padding(8)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 8))
        .accessibilityElement(children: .combine)
        .allowsHitTesting(false)
    }
}
