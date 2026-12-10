import SwiftUI

struct TextureAtlasStatisticsView: View {
    let statistics: TextureAtlasStatistics
    let mode: TextureAtlasViewMode
    var sampled = false
    var semantics: TextureAtlasSemantics?

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            LazyVGrid(
                columns: [GridItem(.adaptive(minimum: 145), alignment: .leading)], alignment: .leading, spacing: 10
            ) {
                metric("Triangle coverage", statistics.coverage.formatted(.percent.precision(.fractionLength(1))))
                if statistics.gutterPixels != nil {
                    metric("Padding footprint", statistics.padding.formatted(.percent.precision(.fractionLength(1))))
                }
                metric("Unused space", statistics.empty.formatted(.percent.precision(.fractionLength(1))))
                metric(sampled ? "Covered samples" : "Covered texels", statistics.coveredTexels.formatted())
                metric(sampled ? "Total samples" : "Total texels", statistics.totalTexels.formatted())
                if let density = statistics.texelsPerWorldUnit {
                    metric(
                        "Texel density",
                        "\(density.formatted(.number.precision(.fractionLength(2)))) px/\(statistics.metricScale ? "m" : "unit")"
                    )
                }
                if let charts = statistics.chartCount { metric("Packed islands", charts.formatted()) }
                if let reused = statistics.reusedIslandCount { metric("Reused islands", reused.formatted()) }
                if let shared = statistics.sharedSwatchCount { metric("Shared patches", shared.formatted()) }
                if let fraction = semantics?.fractions[.vegetation] {
                    metric("Vegetation triangles", fraction.formatted(.percent.precision(.fractionLength(1))))
                }
            }
            HStack(spacing: 16) {
                if mode == .coverage || mode == .coverageUVs {
                    if let gutter = statistics.gutterPixels {
                        Label("Cyan: \(gutter) px padding", systemImage: "square.fill").foregroundStyle(.cyan)
                    }
                    Label("Purple: unused gaps", systemImage: "square.fill").foregroundStyle(.purple)
                    Text("Original colour: mapped surface").foregroundStyle(.secondary)
                    if mode == .coverageUVs {
                        Label("Cyan: UV edges", systemImage: "triangle").foregroundStyle(.cyan)
                    }
                } else if mode == .semantics {
                    SemanticLegend(fractions: semantics?.fractions ?? [:])
                    Text("Dark: padding and gaps").foregroundStyle(.secondary)
                } else if mode == .uvs {
                    Label("Cyan: UV triangle edges", systemImage: "triangle").foregroundStyle(.cyan)
                } else {
                    Text("Baked texture atlas").foregroundStyle(.secondary)
                }
            }.font(.caption)
        }
        .padding(10)
        .background(.quaternary.opacity(0.35), in: RoundedRectangle(cornerRadius: 8))
        .help(
            "Coverage counts unique atlas texel centres inside UV triangles; shared islands count once. Padding is the gutter-width band around those triangles. Unused space includes irregular gaps that may not fit another island."
        )
        .accessibilityIdentifier("texture.atlasStatistics")
    }

    private func metric(_ title: String, _ value: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(title).font(.caption).foregroundStyle(.secondary)
            Text(value).font(.callout.monospacedDigit()).fontWeight(.medium)
        }
    }
}
