import EchoMobile
import SwiftUI

struct TerrainDownloadSection: View {
    let snapshot: SharedProjectSnapshot
    let pairing: DesktopPairing
    let client: DesktopTransferClient
    let activity: ForegroundActivity
    let store: CaptureTerrainStore
    @Binding var working: Bool
    @State private var source = ""
    @State private var area = "photos"
    @State private var message = ""
    @State private var saved: CaptureTerrain?
    @State private var operation: Task<Void, Never>?

    var body: some View {
        Section("Offline elevation") {
            if let saved {
                Label("\(saved.name) · \(saved.verticalDatum)", systemImage: "mountain.2")
                if !saved.attribution.isEmpty { Text(saved.attribution).font(.caption) }
                Button("Remove offline DEM", role: .destructive) {
                    do {
                        try store.remove()
                        self.saved = nil
                        message = ""
                    } catch { message = error.localizedDescription }
                }
            }
            if snapshot.demNames.isEmpty {
                Text("Add a DEM source on the Mac and sync again to download terrain.")
            } else {
                Picker("DEM source", selection: $source) {
                    ForEach(snapshot.demNames.keys.sorted(), id: \.self) { id in
                        Text(snapshot.demNames[id] ?? id).tag(id)
                    }
                }
                Picker("Coverage", selection: $area) {
                    if snapshot.track != nil { Text("Planned track").tag("track") }
                    ForEach(snapshot.polygons) { polygon in
                        Text(polygon.name).tag("polygon-" + polygon.id)
                    }
                    Text("Mac photo locations").tag("photos")
                }
                Text(
                    "One 512 × 512 grid (1 MB) is kept on this device. Downloading replaces the previous grid. No photos are needed on the phone."
                ).font(.footnote)
                Button("Download DEM", systemImage: "arrow.down.circle") { download() }.disabled(source.isEmpty)
            }
            if !message.isEmpty { Text(message) }
        }.disabled(working)
            .onAppear {
                source = snapshot.demNames.keys.sorted().first ?? ""
                if snapshot.track != nil {
                    area = "track"
                } else if let first = snapshot.polygons.first {
                    area = "polygon-" + first.id
                }
                do { saved = try store.load() } catch { message = error.localizedDescription }
            }
            .onDisappear { operation?.cancel() }
    }

    private func download() {
        working = true
        message = "Preparing elevation grid on Mac…"
        operation = activity.keepAwake {
            defer { working = false }
            do {
                let result = try await client.terrain(pairing: pairing, sourceID: source, area: area)
                try Task.checkCancellation()
                try store.save(result)
                saved = result
                message = "Available offline in Map and the capture camera."
            } catch { message = error.localizedDescription }
        }
    }
}
