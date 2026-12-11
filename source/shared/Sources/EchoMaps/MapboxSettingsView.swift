import SwiftUI

public struct MapboxSettingsView: View {
    @EnvironmentObject private var settings: MapboxSettings
    @State private var token = ""
    @State private var saved = false

    public init() {}

    public var body: some View {
        Form {
            Section("Mapbox") {
                SecureField("Public access token (pk.…)", text: $token)
                    .autocorrectionDisabled()
                Button("Save map settings") {
                    settings.save(token)
                    saved = true
                }.disabled(!token.isEmpty && !token.trimmingCharacters(in: .whitespacesAndNewlines).hasPrefix("pk."))
                if saved { Text("Map settings saved on this device.").foregroundStyle(.secondary) }
                Text(
                    "A public Mapbox token enables satellite and street maps. Map imagery requires an internet connection; project overlays stay in Echo."
                )
                .font(.caption).foregroundStyle(.secondary)
                Link("Create a public token", destination: URL(string: "https://account.mapbox.com/access-tokens/")!)
            }
        }.formStyle(.grouped).navigationTitle("Maps")
            .onAppear { token = settings.token }
    }
}
