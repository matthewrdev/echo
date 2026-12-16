import SwiftUI

public struct MapLayerToggle: View {
    private let title: String
    private let symbol: String
    private let detail: String?
    private let color: Color
    @Binding private var visible: Bool

    public init(
        _ title: String, symbol: String, detail: String? = nil, color: Color = .accentColor,
        isOn: Binding<Bool>
    ) {
        self.title = title
        self.symbol = symbol
        self.detail = detail
        self.color = color
        _visible = isOn
    }

    public var body: some View {
        Toggle(isOn: $visible) {
            HStack(spacing: 10) {
                Image(systemName: symbol).font(.body.weight(.medium)).foregroundStyle(color)
                    .frame(width: 25).accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 3) {
                    Text(title).font(.body.weight(.medium))
                    if let detail, !detail.isEmpty {
                        Text(detail).font(.caption).foregroundStyle(.secondary).fixedSize(
                            horizontal: false, vertical: true)
                    }
                }
                Spacer(minLength: 0)
            }
        }
        .toggleStyle(.switch)
        .padding(.horizontal, 12).padding(.vertical, 10)
        .background(.quaternary.opacity(0.55), in: RoundedRectangle(cornerRadius: 12))
    }
}
