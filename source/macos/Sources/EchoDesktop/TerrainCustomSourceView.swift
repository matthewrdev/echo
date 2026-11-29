import SwiftUI

struct TerrainCustomSourceView: View {
    @ObservedObject var library: TerrainSourceLibrary
    @Environment(\.dismiss) private var dismiss
    @State private var name = ""
    @State private var kind = TerrainSourceKind.elevation
    @State private var source = ""
    @State private var datum = ""
    @State private var attribution = ""
    @State private var error: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Add Terrain Source").font(.title2.bold())
            Form {
                TextField("Name", text: $name)
                Picker("Type", selection: $kind) {
                    ForEach(TerrainSourceKind.allCases) { Text($0.title).tag($0) }
                }
                TextField("Raster path or service URL", text: $source)
                Button("Choose Raster…") {
                    let panel = NSOpenPanel()
                    panel.canChooseDirectories = false
                    if panel.runModal() == .OK, let url = panel.url { source = url.path }
                }
                if kind == .elevation { TextField("Vertical datum", text: $datum) }
                TextField("Attribution", text: $attribution)
            }
            Text(
                "Use a georeferenced raster, an ArcGIS ImageServer for elevation, or an ImageServer/MapServer for imagery. Elevations must be in metres; imagery must contain RGB bands."
            ).font(.caption).foregroundStyle(.secondary)
            if let error { Text(error).foregroundStyle(.red) }
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Save Source") {
                    do {
                        try library.save(
                            TerrainSource(
                                id: UUID().uuidString, name: name.trimmingCharacters(in: .whitespacesAndNewlines),
                                kind: kind,
                                region: "Custom", source: source.trimmingCharacters(in: .whitespacesAndNewlines),
                                verticalDatum: datum.trimmingCharacters(in: .whitespacesAndNewlines),
                                attribution: attribution, informationURL: ""))
                        dismiss()
                    } catch { self.error = error.localizedDescription }
                }.keyboardShortcut(.defaultAction).disabled(!valid)
            }
        }.padding(24).frame(width: 540)
    }

    private var valid: Bool {
        let named = !name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        let located = source.hasPrefix("/") || source.hasPrefix("https://") || source.hasPrefix("http://")
        let hasDatum = kind == .imagery || !datum.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
        return named && located && hasDatum
    }
}
