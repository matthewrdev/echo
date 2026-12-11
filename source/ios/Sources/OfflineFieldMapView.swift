import EchoMaps
import MapboxMaps
import SwiftUI

struct OfflineFieldMapView: View {
    let scene: MapScene
    let regionID: String
    @EnvironmentObject private var settings: MapboxSettings
    @State private var testOffline = false
    @State private var originalConnection = true
    @EnvironmentObject private var model: OfflineFieldMapModel

    var body: some View {
        VStack {
            if model.ready {
                OfflineFieldMapCanvas(scene: scene)
                Toggle("Use downloaded map only", isOn: $testOffline).font(.caption).padding(.horizontal)
                    .disabled(model.working)
                Text("Terrain · zoom levels 10–17 · capture bounds plus a small margin")
                    .font(.caption).foregroundStyle(.secondary)
                Text(testOffline ? "Offline mode · downloaded map data only" : model.message).font(.caption).padding(
                    .horizontal)
                HStack {
                    if model.working {
                        ProgressView()
                        Button("Pause") { model.cancel() }
                    } else {
                        Button(model.stored ? "Refresh download" : "Download region") {
                            model.download(scene: scene, regionID: regionID)
                        }.buttonStyle(.borderedProminent).disabled(testOffline)
                        if model.stored { Button("Remove", role: .destructive) { model.remove(regionID: regionID) } }
                    }
                }.padding()
            } else {
                ContentUnavailableView(
                    "Mapbox token required", systemImage: "map",
                    description: Text("Add your public Mapbox token in app settings."))
            }
        }.navigationTitle("Offline field map").navigationBarTitleDisplayMode(.inline)
            .onAppear {
                originalConnection = OfflineSwitch.shared.isMapboxStackConnected
                OfflineSwitch.shared.isMapboxStackConnected = !testOffline && originalConnection
                model.configure(token: settings.token, regionID: regionID)
            }
            .onChange(of: testOffline) { _, value in
                OfflineSwitch.shared.isMapboxStackConnected = !value && originalConnection
            }
            .onDisappear {
                if model.working { model.cancel() }
                OfflineSwitch.shared.isMapboxStackConnected = originalConnection
            }
    }
}
