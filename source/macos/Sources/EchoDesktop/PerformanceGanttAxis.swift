import SwiftUI

struct PerformanceGanttAxis: View {
    let duration: Double
    let title: String

    var body: some View {
        HStack(spacing: 12) {
            Text(title).frame(width: 170, alignment: .leading)
            GeometryReader { geometry in
                ForEach(0...4, id: \.self) { tick in
                    Text(PerformanceDuration.format(duration * Double(tick) / 4))
                        .position(
                            x: max(20, min(geometry.size.width - 25, geometry.size.width * Double(tick) / 4)), y: 10)
                }
            }
            Text("Covered time").frame(width: 85, alignment: .trailing)
        }
        .font(.caption2.monospacedDigit()).foregroundStyle(.secondary)
        .padding(.horizontal, 10).frame(height: 22)
    }
}
