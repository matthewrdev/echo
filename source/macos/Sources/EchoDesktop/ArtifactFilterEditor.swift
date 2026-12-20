import SwiftUI

struct ArtifactFilterEditor: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let artifactID: String
    @State var filter: ProjectArtifactFilter
    @State private var allImages = false
    @State private var syncing = false
    @Environment(\.dismiss) private var dismiss

    private var catalog: ProjectCatalog { workspace.projectCatalog }
    private var existing: Bool {
        catalog.artifacts.first { $0.id == artifactID }?.filters?.contains { $0.id == filter.id } ?? false
    }
    private var sets: [String] { Set((workspace.inspection?.project.images ?? []).flatMap(\.sets)).sorted() }
    private var valid: Bool {
        if filter.kind == "excludeArea" {
            let buffer = filter.bufferMetres ?? 0
            return (allImages || !filter.imageSets.isEmpty) && !syncing
                && (filter.boundary != nil || !filter.polygonIds.isEmpty) && buffer.isFinite && buffer >= 0
        }
        if filter.kind == "clip" { return !filter.polygonIds.isEmpty }
        if filter.kind == "imageSet" { return !filter.imageSets.isEmpty }
        let rangeValid = filter.rangeMetres.isFinite && filter.rangeMetres > 0 && filter.rangeMetres <= 20000
        let demValid = filter.kind != "dem" || (catalog.demSources ?? []).contains { $0.id == filter.demSourceId }
        return !filter.polygonIds.isEmpty && rangeValid && demValid && filter.clearanceMetres >= 0
    }

    private var editorTitle: String {
        if filter.kind == "clip" || filter.kind == "geographic" {
            return existing ? "Edit geographic filter" : "Add geographic filter"
        }
        return (existing ? "Edit " : "Add ") + filter.title
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(editorTitle).font(.title2.bold())
            Toggle("Enabled", isOn: $filter.enabled)
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    if filter.kind == "excludeArea" {
                        AreaExclusionEditor(
                            filter: $filter, syncing: $syncing, polygons: catalog.geoPolygons,
                            photos: workspace.inspection?.project.selectingArtifact(artifactID).images ?? [],
                            allImages: $allImages)
                    } else if filter.kind == "imageSet" {
                        Text(
                            "Include images belonging to any selected set. Future imports into those sets are included."
                        )
                        ForEach(sets, id: \.self) { name in
                            Toggle(name, isOn: selected(name, values: $filter.imageSets))
                        }
                        if sets.isEmpty { Text("Create an image set in Images first.").foregroundStyle(.secondary) }
                    } else {
                        if filter.kind == "clip" || filter.kind == "geographic" {
                            Picker(
                                "Apply to",
                                selection: Binding(
                                    get: { filter.kind },
                                    set: { kind in
                                        filter.kind = kind
                                        filter.polygonMode = kind == "clip" ? "include" : "frustumIntersection"
                                    })
                            ) {
                                Text("Cameras").tag("geographic")
                                Text("Output clipping").tag("clip")
                            }.pickerStyle(.segmented)
                        }
                        if filter.kind == "geographic" {
                            Picker("Include cameras by", selection: $filter.polygonMode) {
                                Text("Frustum intersection").tag("frustumIntersection")
                                Text("Camera location").tag("cameraLocation")
                            }
                        }
                        if filter.kind == "clip" {
                            Picker("Clip output", selection: $filter.polygonMode) {
                                Text("Keep inside").tag("include")
                                Text("Cut out").tag("exclude")
                            }
                        }
                        Text("Geographic polygons").font(.headline)
                        ForEach(catalog.geoPolygons) { polygon in
                            Toggle(polygon.name, isOn: selected(polygon.id, values: $filter.polygonIds))
                        }
                        if catalog.geoPolygons.isEmpty {
                            Text("Add a geographic polygon under Assets first.").foregroundStyle(.secondary)
                        }
                        Text(
                            filter.kind == "clip"
                                ? "Keep inside combines all included areas. Cut out removes areas from the result. Clipping affects fusion and meshing without removing cameras."
                                : "Selected polygons are combined. Separate camera filters must all match."
                        )
                        .font(.caption).foregroundStyle(.secondary)
                        if filter.kind == "dem" || filter.polygonMode == "frustumIntersection" {
                            LabeledContent("Frustum range (metres)") {
                                TextField("Frustum range", value: $filter.rangeMetres, format: .number).frame(
                                    width: 110)
                            }
                            Text(
                                "Uses capture GPS, camera attitude and field of view. Images with missing pose are retained."
                            )
                            .font(.caption).foregroundStyle(.secondary)
                        }
                        if filter.kind == "geographic", filter.polygonMode == "frustumIntersection" {
                            Text(
                                "With one local DEM and no separate DEM filter, Echo checks terrain visibility and shared coverage when elevations are compatible or agree near ground level."
                            )
                            .font(.caption).foregroundStyle(.secondary)
                        }
                        if filter.kind == "dem" { demOptions }
                    }
                    Text("Applies when starting a new run. Saved runs and shared image assets keep their selection.")
                        .font(.caption).foregroundStyle(.secondary)
                }.frame(maxWidth: .infinity, alignment: .leading)
            }
            if let error = workspace.errorMessage { Text(error).foregroundStyle(.red) }
            HStack {
                if existing { Button("Remove filter", role: .destructive) { save(remove: true) } }
                Spacer()
                Button("Cancel") { dismiss() }
                Button(existing ? "Save" : "Add filter") { save(remove: false) }
                    .buttonStyle(.borderedProminent).disabled(!valid || !workspace.canEdit)
            }
        }.padding(24).frame(width: 560, height: 620)
            .onAppear { allImages = existing && filter.imageSets.isEmpty }
    }

    private var demOptions: some View {
        VStack(alignment: .leading, spacing: 10) {
            Picker(
                "DEM source", selection: Binding(get: { filter.demSourceId ?? "" }, set: { filter.demSourceId = $0 })
            ) {
                Text("Choose a DEM…").tag("")
                ForEach(catalog.demSources ?? []) { source in Text(source.name).tag(source.id) }
            }
            if (catalog.demSources ?? []).isEmpty {
                Text("Add a DEM source under Assets first.").foregroundStyle(.secondary)
            }
            LabeledContent("Occlusion clearance (metres)") {
                TextField("Occlusion clearance", value: $filter.clearanceMetres, format: .number).frame(width: 110)
            }
            Toggle(
                "Convert camera heights to DEM datum using a known offset",
                isOn: Binding(
                    get: { filter.cameraHeightOffsetMetres != nil },
                    set: { filter.cameraHeightOffsetMetres = $0 ? 0 : nil }))
            if filter.cameraHeightOffsetMetres != nil {
                LabeledContent("Add to camera altitude (metres)") {
                    TextField(
                        "Height offset",
                        value: Binding(
                            get: { filter.cameraHeightOffsetMetres ?? 0 }, set: { filter.cameraHeightOffsetMetres = $0 }
                        ),
                        format: .number
                    ).frame(width: 110)
                }
            }
            Text(
                "Excludes images only when every sampled focal-area surface in view is terrain-occluded. Uses a 512 × 512 DEM grid; fine ridges may be missed. Missing elevations or unmatched/unknown altitude datums retain images. Local areas under half a degree are supported. Elevations must be in metres. Requires GDAL."
            )
            .font(.caption).foregroundStyle(.secondary)
        }
    }

    private func selected(_ id: String, values: Binding<[String]>) -> Binding<Bool> {
        Binding(
            get: { values.wrappedValue.contains(id) },
            set: { included in
                values.wrappedValue.removeAll { $0 == id }
                if included { values.wrappedValue.append(id) }
            })
    }

    private func save(remove: Bool) {
        var updated = workspace.projectCatalog
        guard let index = updated.artifacts.firstIndex(where: { $0.id == artifactID }) else { return }
        var filters = updated.artifacts[index].filters ?? []
        if let index = filters.firstIndex(where: { $0.id == filter.id }) {
            if remove { filters.remove(at: index) } else { filters[index] = filter }
        } else if !remove {
            filters.append(filter)
        }
        updated.artifacts[index].filters = filters
        workspace.save(catalog: updated) { dismiss() }
    }
}
