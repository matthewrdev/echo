import SwiftUI

struct PerformanceGanttBar: View {
    let row: PerformanceGanttRow
    let start: Double
    let duration: Double
    let selected: Bool
    let select: () -> Void

    private var color: Color {
        switch row.status {
        case .failed: return .red
        case .cancelled, .interrupted: return .orange
        case .reused: return .secondary
        case .running: return .blue
        case .completed: return row.kind == .stage ? .accentColor : row.backend == .metal ? .purple : .teal
        }
    }

    var body: some View {
        Button(action: select) {
            HStack(spacing: 12) {
                HStack(spacing: 5) {
                    if row.status == .reused { Image(systemName: "arrow.triangle.2.circlepath").font(.caption2) }
                    Text(row.title).lineLimit(1).truncationMode(.middle)
                }.frame(width: 170, alignment: .leading)
                GeometryReader { geometry in
                    Canvas { context, size in
                        for tick in 0...4 {
                            let x = size.width * Double(tick) / 4
                            let line = Path(CGRect(x: x, y: 0, width: 1, height: size.height))
                            context.fill(line, with: .color(.secondary.opacity(0.13)))
                        }
                        for interval in row.intervals {
                            let x = max(
                                0, min(size.width - 3, size.width * (interval.start - start) / max(1, duration)))
                            let width = max(3, min(size.width - x, size.width * interval.duration / max(1, duration)))
                            let rect = CGRect(x: x, y: 6, width: width, height: size.height - 12)
                            context.fill(
                                Path(roundedRect: rect, cornerRadius: 3),
                                with: .color(color.opacity(row.status == .reused ? 0.45 : 0.85)))
                        }
                    }
                    if row.intervals.isEmpty {
                        Text("Timing recorded; interval positions unavailable")
                            .font(.caption2).foregroundStyle(.secondary)
                            .frame(width: geometry.size.width, height: geometry.size.height, alignment: .leading)
                    }
                }
                Text(row.durationLabel).monospacedDigit().frame(width: 85, alignment: .trailing)
            }
            .font(.callout)
            .padding(.horizontal, 10)
            .frame(height: 33)
            .background(selected ? Color.accentColor.opacity(0.12) : Color.clear, in: RoundedRectangle(cornerRadius: 5))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .help("\(row.title) · \(row.status.rawValue) · \(row.durationLabel). Click to inspect.")
        .accessibilityLabel("\(row.title), \(row.durationLabel), \(row.status.rawValue)")
        .accessibilityAddTraits(selected ? [.isSelected] : [])
        .accessibilityIdentifier("performance.gantt.\(row.id)")
    }
}
