import SwiftUI

public struct SurfaceDistanceBadge: View {
    @ObservedObject private var measurement: SurfaceDistance
    private let metric: Bool

    public init(_ measurement: SurfaceDistance, metric: Bool) {
        self.measurement = measurement
        self.metric = metric
    }

    public var body: some View {
        if measurement.start != nil {
            HStack(spacing: 10) {
                Image(systemName: "ruler")
                if let distance = measurement.distance {
                    Text(distance.formatted(.number.precision(.fractionLength(3))) + (metric ? " m" : " units"))
                        .monospacedDigit().accessibilityIdentifier("surface-distance")
                } else {
                    Text("Select the second point").accessibilityIdentifier("surface-distance-prompt")
                }
                Button {
                    measurement.clear()
                } label: {
                    Image(systemName: "xmark.circle.fill").frame(width: 32, height: 36).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Clear measurement")
            }
            .font(.callout.weight(.semibold))
            .padding(.leading, 14).padding(.trailing, 6).padding(.vertical, 4)
            .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 14))
            .padding(12)
        }
    }
}
