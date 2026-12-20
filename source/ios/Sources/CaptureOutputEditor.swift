import EchoMobile
import SwiftUI

struct CaptureOutputEditor: View {
    let project: CaptureProject
    let library: CaptureLibrary
    @State var catalog: CaptureOutputs
    let projectSettings: Bool
    @Environment(\.dismiss) private var dismiss
    @State private var error: String?

    var body: some View {
        NavigationStack {
            Group {
                if projectSettings {
                    SharedSettingsEditor(settings: $catalog.settings)
                } else if let index = catalog.outputs.firstIndex(where: { $0.id == catalog.activeID }) {
                    outputForm($catalog.outputs[index])
                }
            }
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) { Button("Save") { save() } }
            }
            .alert("Unable to save", isPresented: Binding(get: { error != nil }, set: { _ in error = nil })) {
                Button("OK") { error = nil }
            } message: {
                Text(error ?? "")
            }
        }
    }

    private func outputForm(_ output: Binding<SharedOutput>) -> some View {
        Form {
            Section("Output") {
                TextField("Name", text: output.name)
                if let ids = output.wrappedValue.imageIds {
                    LabeledContent("Selected photos", value: String(ids.count))
                    Button("Use all project photos") { output.wrappedValue.imageIds = nil }
                } else {
                    Text("All project photos")
                }
                Text("Choose photos and on-device settings in Process. Draw a crop in Map.")
                    .font(.footnote).foregroundStyle(.secondary)
            }
            if !catalog.settings.isEmpty {
                Section("Mac processing") {
                    Toggle(
                        "Override project settings",
                        isOn: Binding(
                            get: { output.wrappedValue.settings != nil },
                            set: { output.wrappedValue.settings = $0 ? catalog.settings : nil }))
                    if let settings = Binding(output.settings) {
                        NavigationLink("Edit output settings") { SharedSettingsEditor(settings: settings) }
                    }
                }
            }
            if !output.wrappedValue.hasExplicitClipping {
                Section("Output boundary") {
                    ForEach(catalog.polygons) { polygon in
                        Toggle(
                            polygon.name,
                            isOn: Binding(
                                get: {
                                    output.wrappedValue.crops(in: catalog.polygons).contains(polygon)
                                },
                                set: { include in
                                    var ids = output.wrappedValue.crops(in: catalog.polygons).map(\.id)
                                    ids.removeAll { $0 == polygon.id }
                                    if include { ids.append(polygon.id) }
                                    output.wrappedValue.geoPolygonIds = ids
                                }))
                    }
                    if catalog.polygons.isEmpty { Text("No polygons").foregroundStyle(.secondary) }
                }
            }
            Section {
                Menu("Add filter", systemImage: "line.3.horizontal.decrease.circle") {
                    Button("Image set") { append("imageSet", to: output) }.disabled(
                        catalog.baseline?.imageSets.isEmpty != false)
                    if output.wrappedValue.hasExplicitClipping {
                        Button("Clip output") { append("clip", to: output) }.disabled(catalog.polygons.isEmpty)
                    }
                    Button("Geographic") { append("geographic", to: output) }.disabled(catalog.polygons.isEmpty)
                    Button("DEM visibility") { append("dem", to: output) }
                        .disabled(catalog.polygons.isEmpty || catalog.baseline?.demNames.isEmpty != false)
                }
            } footer: {
                Text("Filters run on the Mac. Sync to load image sets and elevation sources.")
            }
            ForEach(output.filters) { $filter in
                Section(
                    filter.kind == "clip"
                        ? "Clip output"
                        : filter.kind == "excludeArea"
                            ? "Exclude from area"
                            : filter.kind == "dem"
                                ? "DEM visibility" : filter.kind == "imageSet" ? "Image sets" : "Geographic"
                ) {
                    SharedFilterEditor(filter: $filter, catalog: catalog)
                    Button("Remove filter", role: .destructive) {
                        if filter.kind == "clip" { output.wrappedValue.usesClipFilters = true }
                        let id = filter.id
                        output.wrappedValue.filters.removeAll { $0.id == id }
                    }
                }
            }
        }.navigationTitle("Edit output")
    }

    private func append(_ kind: String, to output: Binding<SharedOutput>) {
        var filter = SharedFilter(kind: kind)
        if kind == "imageSet" {
            filter.imageSets = Array((catalog.baseline?.imageSets ?? []).prefix(1))
        } else {
            filter.polygonIds = Array(catalog.polygons.prefix(1).map(\.id))
            if kind == "clip" { filter.polygonMode = "include" }
            if kind == "dem" { filter.demSourceId = catalog.baseline?.demNames.keys.sorted().first }
        }
        output.wrappedValue.filters.append(filter)
    }

    private func save() {
        do {
            if !projectSettings, let output = catalog.active {
                guard !output.name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else {
                    throw MobileError("Enter an output name.")
                }
                for filter in output.filters {
                    let empty =
                        filter.kind == "imageSet"
                        ? filter.imageSets.isEmpty : filter.polygonIds.isEmpty && filter.boundary == nil
                    guard !empty, filter.rangeMetres > 0, filter.rangeMetres <= 20000, filter.clearanceMetres >= 0
                    else {
                        throw MobileError("Choose inputs for each filter and check the range and clearance.")
                    }
                }
                catalog.refreshCrop(for: output)
            }
            try library.saveOutputs(catalog, in: project)
            dismiss()
        } catch { self.error = error.localizedDescription }
    }
}
