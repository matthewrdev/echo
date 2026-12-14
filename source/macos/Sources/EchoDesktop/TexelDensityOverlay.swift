import EchoDensity
import EchoRendering
import SceneKit
import SwiftUI

struct TexelDensityOverlay: View {
    let density: TexelDensity
    let metric: Bool
    let heatmap: Bool
    @ObservedObject var hover: TexelDensityHover
    let scene: SCNScene?
    @AppStorage("viewer.texelDensityAutoRange") private var automatic = false
    @State private var applied = TexelDensityScale.absolute
    private var requested: TexelDensityScale? {
        guard heatmap else { return nil }
        return automatic ? .automatic(density.range) : .absolute
    }
    @AppStorage("viewer.texelDensityUnit") private var unit = TexelDensityUnit.metre

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("Texel density").fontWeight(.semibold)
            if heatmap {
                Picker("Colour scale", selection: $automatic) {
                    Text("Absolute").tag(false)
                    Text("Auto range").tag(true)
                }
                .labelsHidden().pickerStyle(.segmented).controlSize(.small)
                .help("Absolute uses a fixed scale. Auto range spans the lowest and highest density on this model.")
            }
            if metric && heatmap {
                Picker("Density units", selection: $unit) {
                    ForEach(TexelDensityUnit.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                }
                .labelsHidden().pickerStyle(.segmented).controlSize(.small)
            }
            if heatmap {
                if applied != requested {
                    ProgressView("Updating colours…").controlSize(.small)
                } else {
                    TexelDensityLegend(scale: applied, metric: metric, unit: unit)
                }
            }
            if let index = hover.face, density.perFace.indices.contains(index) {
                Text("Here  \(reading(density.perFace[index]))")
            } else {
                Text("Hover over the model for a local reading").foregroundStyle(.secondary)
            }
            if !heatmap { Text("Average  \(reading(density.average))") }
            if !metric { Text("Model scale unknown").foregroundStyle(.secondary) }
        }
        .font(.caption.monospacedDigit())
        .frame(width: 268, alignment: .leading)
        .padding(9)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 8))
        .padding(10)
        .allowsHitTesting(heatmap)
        .task(id: requested) {
            guard let requested, let node = scene?.rootNode.childNode(withName: "artifact", recursively: false) else {
                applied = .absolute
                return
            }
            do {
                try await TexelDensityRecolour.apply(requested, density: density, to: node)
            } catch { return }
            applied = requested
        }
    }

    private func reading(_ value: Double) -> String {
        guard value.isFinite else { return "Unavailable" }
        let format = FloatingPointFormatStyle<Double>.number.precision(.significantDigits(3))
        let linear = value.formatted(format)
        guard metric else { return "\(linear) texels/unit" }
        if heatmap { return "\(unit.convert(value).formatted(format)) \(unit.rawValue)" }
        let area = TexelDensityUnit.squareCentimetre.convert(value).formatted(format)
        return "\(linear) texels/m · \(area) texels/cm²"
    }
}
