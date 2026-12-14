import Charts
import SwiftUI

struct ArtifactStorageChart: View {
    let groups: [ArtifactStorageGroup]
    let total: Int64

    var body: some View {
        if total == 0 {
            ContentUnavailableView("No generated files", systemImage: "internaldrive")
        } else {
            HStack(spacing: 56) {
                Chart(groups) { group in
                    SectorMark(angle: .value("Bytes", group.bytes))
                        .foregroundStyle(color(for: group))
                        .accessibilityLabel(group.title)
                        .accessibilityValue(group.size)
                }
                .aspectRatio(1, contentMode: .fit)
                .frame(maxWidth: 430)
                ScrollView {
                    VStack(spacing: 0) {
                        ForEach(groups) { group in
                            HStack(spacing: 10) {
                                Circle().fill(color(for: group)).frame(width: 10, height: 10)
                                Text(group.title)
                                Spacer()
                                Text(group.size)
                                Text(share(of: group))
                                    .foregroundStyle(.secondary)
                                    .frame(width: 65, alignment: .trailing)
                            }
                            .padding(.vertical, 9)
                            if group.id != groups.last?.id { Divider() }
                        }
                    }
                    .monospacedDigit()
                    .padding(.trailing, 12)
                }
                .scrollBounceBehavior(.basedOnSize)
                .frame(width: 390, height: min(510, CGFloat(groups.count) * 38))
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    private func share(of group: ArtifactStorageGroup) -> String {
        let fraction = Double(group.bytes) / Double(total)
        if fraction > 0 && fraction < 0.001 { return "<0.1%" }
        return fraction.formatted(.percent.precision(.fractionLength(1)))
    }

    private func color(for group: ArtifactStorageGroup) -> Color {
        if group.items.isEmpty { return .gray }
        let palette: [Color] = [.blue, .orange, .teal, .purple, .pink, .green, .indigo, .yellow, .brown, .cyan, .mint]
        let index = groups.firstIndex { $0.id == group.id } ?? 0
        return palette[index % palette.count]
    }
}
