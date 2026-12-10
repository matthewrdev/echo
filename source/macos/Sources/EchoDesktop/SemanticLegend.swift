import SwiftUI

/// Colour key for semantic classes, optionally with each class's share.
struct SemanticLegend: View {
    var labels: [SemanticLabel] = [.vegetation, .mixed, .rock, .unknown]
    var fractions: [SemanticLabel: Double] = [:]

    var body: some View {
        HStack(spacing: 14) {
            ForEach(labels, id: \.self) { label in
                let colour = label.colour
                Label {
                    if let fraction = fractions[label] {
                        Text("\(label.rawValue) \(fraction.formatted(.percent.precision(.fractionLength(1))))")
                    } else {
                        Text(label.rawValue)
                    }
                } icon: {
                    Image(systemName: "square.fill").foregroundStyle(
                        Color(red: Double(colour.x) / 255, green: Double(colour.y) / 255, blue: Double(colour.z) / 255))
                }
            }
        }
        .accessibilityElement(children: .combine)
    }
}
