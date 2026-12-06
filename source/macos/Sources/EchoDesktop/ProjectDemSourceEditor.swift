import SwiftUI

struct ProjectDemSourceEditor: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @Environment(\.dismiss) private var dismiss
    @State var source: ProjectDemSource
    private var provider: TerrainSource? {
        TerrainSourceCatalog.sources.first { $0.id == source.providerId }
    }
    private var used: Bool {
        workspace.projectCatalog.artifacts.contains { artifact in
            (artifact.filters ?? []).contains { $0.demSourceId == source.id }
        }
    }
    private var existing: Bool { (workspace.projectCatalog.demSources ?? []).contains { $0.id == source.id } }
    private var missingRequirement: String? {
        if source.name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return "Enter a name for this DEM source."
        }
        if source.source.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return provider?.isOnline == false
                ? "Choose the downloaded elevation raster to enable Save."
                : "Choose an elevation raster or enter an ArcGIS ImageServer URL to enable Save."
        }
        if source.verticalDatum.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
            return "Enter the raster’s vertical datum, or ‘unknown’."
        }
        return nil
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(existing ? "Edit DEM source" : "Add DEM source").font(.title2.bold())
            TerrainProviderPicker(
                sources: TerrainSourceCatalog.sources.filter { $0.kind == .elevation },
                selected: Binding(get: { source.providerId ?? "" }, set: selectProvider))
            if let provider, let url = URL(string: provider.informationURL) {
                Link(provider.isOnline ? "Provider & usage terms" : "Open \(provider.name) downloads", destination: url)
                if !provider.isOnline {
                    Text(
                        "Download an elevation raster covering your project, then select it with Choose raster… below."
                    )
                    .font(.callout)
                }
                Text(
                    provider.accessNotes
                        ?? "Download a georeferenced raster from the provider, then choose it below. Access and usage terms vary by dataset."
                )
                .font(.caption).foregroundStyle(.secondary)
            }
            Form {
                TextField("Name", text: $source.name)
                TextField("Raster path or ArcGIS ImageServer URL", text: $source.source)
                Button("Choose raster…") {
                    let panel = NSOpenPanel()
                    panel.canChooseDirectories = false
                    if panel.runModal() == .OK, let url = panel.url { source.source = url.path }
                }
                TextField("Vertical datum", text: $source.verticalDatum)
                TextField("Attribution", text: $source.attribution)
            }
            Text(
                "Use numeric elevations in metres, not hillshade or colour imagery. Enter the raster’s vertical datum, or ‘unknown’. Online ImageServer sources download the camera and focal area when a new run starts."
            )
            .font(.caption).foregroundStyle(.secondary)
            if let missingRequirement {
                Label(missingRequirement, systemImage: "info.circle")
                    .font(.callout).foregroundStyle(.secondary)
            }
            if let error = workspace.errorMessage { Text(error).foregroundStyle(.red) }
            HStack {
                if existing {
                    Button("Remove source", role: .destructive) { save(remove: true) }.disabled(used)
                        .help(used ? "Remove filters referencing this DEM first." : "Remove DEM source")
                }
                Spacer()
                Button("Cancel") { dismiss() }
                Button("Save") { save(remove: false) }.buttonStyle(.borderedProminent)
                    .disabled(!workspace.canEdit || missingRequirement != nil)
            }
        }.padding(24).frame(width: 680)
    }

    private func selectProvider(_ id: String) {
        source.providerId = id.isEmpty ? nil : id
        guard let preset = TerrainSourceCatalog.sources.first(where: { $0.id == id }) else { return }
        source.name = preset.name
        source.source = preset.source
        source.verticalDatum = preset.verticalDatum.isEmpty ? "unknown" : preset.verticalDatum
        source.attribution = preset.attribution
    }

    private func save(remove: Bool) {
        var catalog = workspace.projectCatalog
        var sources = catalog.demSources ?? []
        if let index = sources.firstIndex(where: { $0.id == source.id }) {
            if remove { sources.remove(at: index) } else { sources[index] = source }
        } else if !remove {
            sources.append(source)
        }
        catalog.demSources = sources
        workspace.save(catalog: catalog) { dismiss() }
    }
}
