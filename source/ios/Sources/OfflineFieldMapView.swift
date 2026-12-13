import EchoMaps
import SwiftUI

struct OfflineFieldMapView: View {
    let scene: MapScene
    let regionID: String
    @EnvironmentObject private var settings: MapboxSettings
    @EnvironmentObject private var model: OfflineFieldMapModel
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        NavigationStack {
            Form {
                if model.ready {
                    Section {
                        if model.working {
                            ProgressView()
                            Button("Pause download") { model.cancel() }
                        } else {
                            Button(model.stored ? "Refresh download" : "Download region") {
                                model.download(scene: scene, regionID: regionID)
                            }
                            if model.stored {
                                Button("Remove download", role: .destructive) { model.remove(regionID: regionID) }
                            }
                        }
                        if !model.message.isEmpty { Text(model.message).font(.caption).foregroundStyle(.secondary) }
                    } footer: {
                        Text(
                            "Saves the current style around this capture at zoom levels 10–17. The map uses downloaded data automatically when offline."
                        )
                    }
                } else {
                    Text("Add a public Mapbox token in map settings to download this region.")
                }
            }.navigationTitle("Offline download").navigationBarTitleDisplayMode(.inline)
                .toolbar { Button("Done") { dismiss() } }
        }.onAppear { model.configure(token: settings.token, regionID: regionID) }
    }
}
