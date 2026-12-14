import SwiftUI

public struct TexelDensityLegend: View {
    let applied: TexelDensityScale
    let metric: Bool
    let unit: TexelDensityUnit

    public init(scale: TexelDensityScale, metric: Bool, unit: TexelDensityUnit) {
        self.applied = scale
        self.metric = metric
        self.unit = unit
    }

    @ViewBuilder
    public var body: some View {
        let ticks = applied.ticks
        let colours = TexelDensityScale.colours.map {
            Color(.sRGBLinear, red: Double($0.x), green: Double($0.y), blue: Double($0.z))
        }
        if ticks.count == 1 {
            HStack {
                Image(systemName: "square.fill").foregroundStyle(colours[1])
                Text("Uniform · \(label(ticks[0])) \(metric ? unit.rawValue : "texels/unit")")
            }
        } else {
            GeometryReader { proxy in
                LinearGradient(colors: colours, startPoint: .leading, endPoint: .trailing)
                    .clipShape(Capsule()).padding(.horizontal, proxy.size.width / 8)
            }.frame(height: 8)
            HStack(spacing: 0) {
                ForEach(ticks.indices, id: \.self) { index in
                    Text(label(ticks[index])).lineLimit(1).minimumScaleFactor(0.7).frame(maxWidth: .infinity)
                }
            }
            Text("Log scale · \(metric ? unit.rawValue : "texels/unit")").foregroundStyle(.secondary)
        }
    }

    private func label(_ tick: Double) -> String {
        let prefix = applied == .absolute ? (tick == 1 ? "≤" : tick == 1000 ? "≥" : "") : ""
        let value = metric ? unit.convert(tick) : tick
        if value >= 100_000 || (value > 0 && value < 0.0001) {
            return prefix + value.formatted(.number.notation(.scientific).precision(.significantDigits(1...3)))
        }
        return prefix + value.formatted(.number.precision(.significantDigits(1...4)))
    }

}
