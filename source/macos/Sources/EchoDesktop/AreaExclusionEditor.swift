import EchoMaps
import EchoMobile
import SwiftUI

struct AreaExclusionEditor: View {
    @Binding var filter: ProjectArtifactFilter
    @Binding var syncing: Bool
    let polygons: [ProjectGeoPolygon]
    let photos: [Photo]
    @State private var error: String?
    @Binding var allImages: Bool

    var body: some View {
        Text("Exclude by camera GPS").font(.headline)
        HStack {
            Button(filter.boundary == nil ? "Download Arapiles park boundary" : "Refresh Arapiles boundary") {
                syncing = true
                error = nil
                Task {
                    defer { syncing = false }
                    do { filter.boundary = try await ArapilesBoundary().download() } catch {
                        self.error = error.localizedDescription
                    }
                }
            }.disabled(syncing)
            if syncing { ProgressView().controlSize(.small) }
            if filter.boundary != nil {
                Button("Remove boundary") { filter.boundary = nil }.disabled(syncing)
            }
        }
        if let error { Text(error).foregroundStyle(.red) }
        if let boundary = filter.boundary {
            Text("\(boundary.name) · \(boundary.rings.count) parcels")
            Link(
                "\(boundary.source) · Retrieved \(boundary.retrieved)",
                destination: URL(
                    string: "https://discover.data.vic.gov.au/dataset/parks-and-conservation-reserves-parkres")!
            )
            .font(.caption)
            Link(
                "Creative Commons Attribution 4.0",
                destination: URL(string: "https://creativecommons.org/licenses/by/4.0/")!
            ).font(.caption)
            Text("Park land boundary only. Airspace, permits and temporary restrictions are not checked.")
                .font(.caption).foregroundStyle(.secondary)
        }
        ForEach(polygons) { polygon in
            Toggle(polygon.name, isOn: membership(polygon.id, in: $filter.polygonIds))
        }
        LabeledContent("Outward buffer (metres)") {
            TextField(
                "Buffer", value: Binding(get: { filter.bufferMetres ?? 0 }, set: { filter.bufferMetres = $0 }),
                format: .number
            ).frame(width: 90)
        }
        Text("Apply to").font(.headline)
        Toggle("All images, including unassigned photos", isOn: $allImages)
            .onChange(of: allImages) { _, all in
                if all { filter.imageSets = [] }
            }
        if !allImages {
            ForEach(Array(Set(photos.flatMap(\.sets) + filter.imageSets)).sorted(), id: \.self) { name in
                Toggle(name, isOn: membership(name, in: $filter.imageSets))
            }
            if filter.imageSets.isEmpty { Text("Choose at least one image set.").foregroundStyle(.secondary) }
        }
        if filter.boundary != nil || !filter.polygonIds.isEmpty {
            let scoped = allImages || !filter.imageSets.isEmpty
            let preview = AreaExclusionPreview(filter: filter, polygons: polygons, photos: scoped ? photos : [])
            if scoped {
                Text(
                    "\(preview.excluded) of \(preview.total) would be excluded by this rule · \(preview.missing) missing GPS retained"
                )
            }
            MapboxMap(scene: preview.scene).frame(height: 250)
            Text(
                "Red cameras match this rule. Blue cameras are outside. Shading shows the original boundary without the buffer."
            )
            .font(.caption).foregroundStyle(.secondary)
        }
    }

    private func membership(_ id: String, in values: Binding<[String]>) -> Binding<Bool> {
        Binding(
            get: { values.wrappedValue.contains(id) },
            set: { include in
                values.wrappedValue.removeAll { $0 == id }
                if include { values.wrappedValue.append(id) }
            })
    }
}
