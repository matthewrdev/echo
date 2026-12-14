import SwiftUI

public struct MapboxMap: View {
    @EnvironmentObject private var settings: MapboxSettings
    private let scene: MapScene
    private let onEvent: (MapEvent) -> Void
    @State private var loaded = false
    @State private var failed = false
    @State private var configuring = false

    public init(scene: MapScene, onEvent: @escaping (MapEvent) -> Void = { _ in }) {
        self.scene = scene
        self.onEvent = onEvent
    }

    public var body: some View {
        Group {
            if !settings.token.hasPrefix("pk.") {
                ContentUnavailableView {
                    Label("Set up maps", systemImage: "map")
                } description: {
                    Text("Add a public Mapbox token in map settings.")
                } actions: {
                    Button("Map settings") { configuring = true }
                }
            } else if failed {
                ContentUnavailableView {
                    Label("Map could not load", systemImage: "wifi.exclamationmark")
                } description: {
                    Text("Check your connection and Mapbox token.")
                } actions: {
                    Button("Retry") {
                        loaded = false
                        failed = false
                    }
                    Button("Map settings") { configuring = true }
                }
            } else {
                MapboxWebView(
                    token: settings.token, scene: scene,
                    onEvent: { event in
                        if event.kind == "loaded" { loaded = true }
                        onEvent(event)
                    },
                    onFailure: { failed = true }
                )
                .id(settings.token)
                .overlay {
                    if !loaded {
                        ProgressView("Loading map…")
                            .padding().background(.regularMaterial, in: RoundedRectangle(cornerRadius: 8))
                            .task(id: settings.token) {
                                do {
                                    try await Task.sleep(for: .seconds(30))
                                    if !loaded { failed = true }
                                } catch {}
                            }
                    }
                }
            }
        }
        .onChange(of: settings.token) { _, _ in
            loaded = false
            failed = false
        }
        .sheet(isPresented: $configuring) {
            VStack {
                MapboxSettingsView()
                Button("Done") { configuring = false }.padding()
            }.frame(minWidth: 300, minHeight: 300)
        }
    }
}
