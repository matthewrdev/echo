import EchoDrone
import SwiftUI

struct DroneImportEntryPoint: View {
    let sources: [DroneSource]
    let inProject: Bool
    let open: (DroneSource?) -> Void

    var body: some View {
        let title = inProject ? "Import from Drone Storage…" : "Drone Import…"
        if sources.count == 1, let source = sources.first {
            Button {
                open(source)
            } label: {
                Label(title, systemImage: "sdcard").frame(maxWidth: .infinity)
            }
            .controlSize(.large)
            if !inProject { Text(source.name).font(.caption).foregroundStyle(.secondary) }
        } else if !sources.isEmpty {
            Menu {
                ForEach(sources) { source in
                    Button(source.name) { open(source) }
                }
            } label: {
                Label(title, systemImage: "sdcard").frame(maxWidth: .infinity)
            }
            .controlSize(.large)
        } else if inProject {
            Button(title, systemImage: "sdcard") {}.disabled(true)
        }
        Button("Import from DJI over Wi-Fi…", systemImage: "wifi") { open(nil) }
            .controlSize(.large)
    }
}
