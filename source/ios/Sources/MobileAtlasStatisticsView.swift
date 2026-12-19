import EchoAtlas
import EchoMobile
import SwiftUI

struct MobileAtlasStatisticsView: View {
    let data: MobileAtlasPresentation
    let mode: TextureAtlasViewMode

    var body: some View {
        let statistics = data.statistics
        let artifact = data.artifact
        VStack(alignment: .leading, spacing: 12) {
            Text("\(data.width) × \(data.height) atlas").font(.headline)
            LazyVGrid(
                columns: [GridItem(.adaptive(minimum: 145), alignment: .leading)], alignment: .leading, spacing: 12
            ) {
                metric("Triangle coverage", percent(statistics.coverage))
                if artifact.gutterPixels != nil { metric("Padding footprint", percent(statistics.padding)) }
                metric("Unused space", percent(statistics.empty))
                metric(data.sampled ? "Covered samples" : "Covered texels", statistics.coveredTexels.formatted())
                metric(data.sampled ? "Total samples" : "Total texels", statistics.totalTexels.formatted())
                if let value = artifact.gutterPixels { metric("Gutter", "\(value) px") }
                if let value = artifact.texelsPerWorldUnit {
                    metric("Texel density", "\(number(value)) px/\(statistics.metricScale ? "m" : "unit")")
                }
                if let value = artifact.chartCount { metric("Packed islands", value.formatted()) }
                if let value = artifact.reusedIslandCount { metric("Reused islands", value.formatted()) }
                if let value = artifact.sharedSwatchCount { metric("Shared patches", value.formatted()) }
            }
            if mode == .semantics, let semantics = data.semantics {
                ForEach(SemanticLabel.allCases, id: \.self) { label in
                    let colour = label.colour
                    Text("\(label.rawValue): \(percent(semantics.fractions[label] ?? 0))")
                        .foregroundStyle(
                            Color(
                                red: Double(colour.x) / 255, green: Double(colour.y) / 255, blue: Double(colour.z) / 255
                            ))
                }
                Text("Dark: padding and gaps")
            }
            if mode == .coverage || mode == .coverageUVs {
                if artifact.gutterPixels != nil { Text("Cyan: padding").foregroundStyle(.cyan) }
                Text("Purple: unused gaps").foregroundStyle(.purple)
                Text("Original colour: mapped surface")
            }
            if mode == .uvs || mode == .coverageUVs { Text("Cyan: UV triangle edges").foregroundStyle(.cyan) }
            Text(
                "Coverage counts unique texel centres inside UV triangles; shared islands count once. Padding is the gutter-width band around those triangles. Unused gaps may not fit another island."
            )
            if data.sampled {
                Text(
                    "Coverage and padding are estimated from a \(statistics.width) × \(statistics.height) sample grid. Padding is rounded up to the nearest sample."
                )
            }
            if artifact.gutterPixels == nil {
                Text(
                    "Packing metadata was not saved with this run. Padding cannot be separated from unused space; density and island reuse metrics are unavailable."
                )
            }
            if let layout = artifact.layout {
                DisclosureGroup("Packing heuristics and quality") {
                    VStack(alignment: .leading, spacing: 10) {
                        Text(layout)
                        if let value = artifact.coverageFraction { metric("Saved packing coverage", percent(value)) }
                        if let value = artifact.baselineTexelsPerWorldUnit { metric("Baseline density", number(value)) }
                        if let value = artifact.reusedPatternIslandCount {
                            metric("Reused pattern islands", value.formatted())
                        }
                        if let value = artifact.sharedPatternCount { metric("Shared patterns", value.formatted()) }
                        if let value = artifact.vegetationChartCount { metric("Vegetation islands", value.formatted()) }
                        if let value = artifact.vegetationTextureScale {
                            metric("Vegetation texture scale", number(value))
                        }
                        if let value = artifact.seamEdges { metric("Seam edges", value.formatted()) }
                        if let value = artifact.meanSeamDifferenceBefore {
                            metric("Seam difference before", number(value))
                        }
                        if let value = artifact.meanSeamDifferenceAfter {
                            metric("Seam difference after", number(value))
                        }
                    }.padding(.top, 8)
                }
            }
        }
        .font(.caption)
        .accessibilityIdentifier("texture.atlasStatistics")
    }

    private func percent(_ value: Double) -> String { value.formatted(.percent.precision(.fractionLength(1))) }
    private func number(_ value: Double) -> String { value.formatted(.number.precision(.fractionLength(2))) }

    private func metric(_ title: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(title).font(.caption).foregroundStyle(.secondary)
            Text(value).font(.callout.monospacedDigit())
        }
    }
}
