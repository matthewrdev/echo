import SwiftUI

struct TerrainSourcePicker: View {
    let kind: TerrainSourceKind
    @ObservedObject var library: TerrainSourceLibrary
    @Binding var selected: String
    @Binding var input: String
    let changed: (TerrainSource?) -> Void

    private var source: TerrainSource? { library.sources.first { $0.id == selected } }

    var body: some View {
        GroupBox(kind.title) {
            VStack(alignment: .leading, spacing: 8) {
                Picker("Source", selection: $selected) {
                    Text("Local raster…").tag("")
                    ForEach(library.sources.filter { $0.kind == kind }) { source in
                        Text("\(source.name) · \(source.region)\(source.isOnline ? " · online" : " · raster")")
                            .tag(source.id)
                    }
                }.labelsHidden()
                if source?.isOnline == true {
                    Text("Downloads the chosen area when you build.").font(.caption).foregroundStyle(.secondary)
                } else {
                    HStack {
                        Text(input.isEmpty ? "Choose a georeferenced raster covering the terrain area." : input)
                            .font(.caption).lineLimit(2).textSelection(.enabled)
                        Spacer()
                        Button("Choose Raster…") {
                            let panel = NSOpenPanel()
                            if panel.runModal() == .OK, let url = panel.url { input = url.path }
                        }
                    }
                    if source != nil {
                        Text("Download a raster from the provider, then choose it here.")
                            .font(.caption).foregroundStyle(.secondary)
                    }
                }
                if let notes = source?.accessNotes {
                    Text(notes).font(.caption).foregroundStyle(.secondary)
                }
                if let source, let url = URL(string: source.informationURL), !source.informationURL.isEmpty {
                    Link("Provider, downloads & usage terms", destination: url).font(.caption)
                }
            }.padding(6).frame(maxWidth: .infinity, alignment: .leading)
        }
        .onChange(of: selected) { _, _ in
            input = source?.source ?? ""
            changed(source)
        }
    }
}
