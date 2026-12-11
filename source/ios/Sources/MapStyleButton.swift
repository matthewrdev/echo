import SwiftUI

struct MapStyleButton: View {
    @Binding var style: MobileMapStyle

    var body: some View {
        Button {
            style = style.next
        } label: {
            Image(systemName: style.symbol).frame(width: 44, height: 44)
        }
        .buttonStyle(.plain)
        .background(.regularMaterial, in: Circle())
        .accessibilityLabel("Map type: \(style.title)")
        .accessibilityHint("Switch to \(style.next.title)")
        .accessibilityIdentifier("map-style-cycle")
    }
}
