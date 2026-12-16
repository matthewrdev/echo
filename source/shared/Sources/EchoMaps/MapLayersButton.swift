import SwiftUI

public struct MapLayersButton<Content: View>: View {
    @State private var presented = false
    private let content: () -> Content

    public init(@ViewBuilder content: @escaping () -> Content) {
        self.content = content
    }

    public var body: some View {
        Button {
            presented = true
        } label: {
            Image(systemName: "square.3.layers.3d")
                .font(.system(size: 21, weight: .semibold))
                .foregroundStyle(.white)
                .frame(width: 48, height: 48)
                .background(Color.accentColor, in: Circle())
                .shadow(color: .black.opacity(0.24), radius: 5, y: 2)
                .contentShape(Circle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel("Map layers")
        .accessibilityIdentifier("map-layers")
        .help("Map layers")
        .sheet(isPresented: $presented) {
            #if os(iOS)
                panel
                    .presentationDetents([.medium, .large])
                    .presentationDragIndicator(.visible)
                    .presentationCornerRadius(24)
            #else
                panel.frame(width: 420, height: 470)
            #endif
        }
    }

    private var panel: some View {
        VStack(spacing: 10) {
            HStack {
                Image(systemName: "square.3.layers.3d").foregroundStyle(Color.accentColor).frame(width: 40)
                Spacer()
                Text("Map layers").font(.headline)
                Spacer()
                Button {
                    presented = false
                } label: {
                    Image(systemName: "xmark").font(.body.bold()).frame(width: 40, height: 40)
                        .background(.quaternary, in: Circle())
                }.buttonStyle(.plain).accessibilityLabel("Close map layers")
                    #if os(macOS)
                        .keyboardShortcut(.cancelAction)
                    #endif
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 8) {
                    content()
                    Text("Visibility only. Processing settings stay unchanged.")
                        .font(.caption).foregroundStyle(.secondary).padding(.vertical, 6)
                }.frame(maxWidth: .infinity, alignment: .leading)
            }
        }
        .labelStyle(.titleAndIcon).buttonStyle(.automatic).controlSize(.regular)
        .padding(16)
        .accessibilityIdentifier("map-layers-panel")
    }
}
