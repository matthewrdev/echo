import SwiftUI

struct ProjectArtifactInputsEditor: View {
    @Binding var artifact: ProjectArtifact
    let photos: [Photo]
    let polygons: [ProjectGeoPolygon]
    var addPhotoSet: (() -> Void)? = nil
    var importPhotoSet: (() -> Void)? = nil
    var addPolygon: (() -> Void)? = nil
    var canEdit = true
    @State private var imageQuery = ""

    private var polygonSelection: [String]? { artifact.geoPolygonIds ?? artifact.geoPolygonId.map { [$0] } }
    private var filteredPhotos: [Photo] {
        imageQuery.isEmpty ? photos : photos.filter { $0.name.localizedCaseInsensitiveContains(imageQuery) }
    }

    private var photoSets: [String] { Set(photos.flatMap(\.sets)).sorted() }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            GroupBox("Images") {
                VStack(alignment: .leading, spacing: 8) {
                    Toggle(
                        "Include all images",
                        isOn: Binding(
                            get: { artifact.imageIds == nil },
                            set: { artifact.imageIds = $0 ? nil : photos.map(\.id) }))
                    Text("Only enabled images are processed. Include all also covers future imports.")
                        .font(.caption).foregroundStyle(.secondary)
                    HStack {
                        if let addPhotoSet { Button("New photo set…", action: addPhotoSet).disabled(!canEdit) }
                        if let importPhotoSet { Button("Import photo set…", action: importPhotoSet).disabled(!canEdit) }
                    }
                    if artifact.imageIds != nil {
                        if !photoSets.isEmpty {
                            DisclosureGroup("Photo sets") {
                                VStack(alignment: .leading, spacing: 6) {
                                    ForEach(photoSets, id: \.self) { name in
                                        Toggle(name, isOn: setSelection(name))
                                    }
                                }.padding(.leading, 12)
                            }
                        }
                        TextField("Search images", text: $imageQuery)
                        HStack {
                            Text("\(artifact.imageIds?.count ?? 0) of \(photos.count) selected")
                            Spacer()
                            Button("Select all") { artifact.imageIds = photos.map(\.id) }
                            Button("Clear") { artifact.imageIds = [] }
                        }.font(.caption)
                        ScrollView {
                            LazyVStack(alignment: .leading, spacing: 6) {
                                ForEach(filteredPhotos) { photo in
                                    Toggle(isOn: selection(photo.id, values: $artifact.imageIds)) {
                                        Text(photo.name + (photo.enabled ? "" : " (disabled)"))
                                            .lineLimit(1).help(photo.name)
                                    }
                                }
                            }.frame(maxWidth: .infinity, alignment: .leading)
                        }.frame(height: min(160, CGFloat(max(1, filteredPhotos.count) * 26)))
                    }
                }.padding(8).frame(maxWidth: .infinity, alignment: .leading)
            }
            GroupBox("Geographic polygons") {
                VStack(alignment: .leading, spacing: 8) {
                    Toggle(
                        "Include all geographic polygons",
                        isOn: Binding(
                            get: { polygonSelection == nil },
                            set: {
                                artifact.geoPolygonIds = $0 ? nil : polygons.map(\.id)
                                artifact.geoPolygonId = nil
                            }))
                    Text(
                        "Included polygons define the combined processing area. Include all also covers future polygons."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    if let addPolygon {
                        Button("New geographic polygon…", action: addPolygon).disabled(!canEdit)
                    }
                    if polygonSelection != nil {
                        ScrollView {
                            VStack(alignment: .leading, spacing: 6) {
                                ForEach(polygons) { polygon in
                                    Toggle(
                                        polygon.name,
                                        isOn: Binding(
                                            get: { polygonSelection?.contains(polygon.id) ?? true },
                                            set: { included in
                                                var selected = polygonSelection ?? polygons.map(\.id)
                                                selected.removeAll { $0 == polygon.id }
                                                if included { selected.append(polygon.id) }
                                                artifact.geoPolygonIds = selected
                                                artifact.geoPolygonId = nil
                                            }))
                                }
                            }.frame(maxWidth: .infinity, alignment: .leading)
                        }.frame(height: min(120, CGFloat(polygons.count * 26)))
                        Text("Selecting none applies no named polygon boundary.")
                            .font(.caption).foregroundStyle(.secondary)
                    }
                    if polygons.isEmpty {
                        Text("No geographic polygons in this project.").font(.caption).foregroundStyle(.secondary)
                    }
                }.padding(8).frame(maxWidth: .infinity, alignment: .leading)
            }
        }
    }

    private func setSelection(_ name: String) -> Binding<Bool> {
        let ids = Set(photos.filter { $0.sets.contains(name) }.map(\.id))
        return Binding(
            get: { ids.isSubset(of: Set(artifact.imageIds ?? photos.map(\.id))) },
            set: { included in
                var selected = Set(artifact.imageIds ?? photos.map(\.id))
                if included { selected.formUnion(ids) } else { selected.subtract(ids) }
                artifact.imageIds = photos.map(\.id).filter { selected.contains($0) }
            })
    }

    private func selection(_ id: String, values: Binding<[String]?>) -> Binding<Bool> {
        Binding(
            get: { values.wrappedValue?.contains(id) ?? true },
            set: { included in
                var selected = values.wrappedValue ?? photos.map(\.id)
                selected.removeAll { $0 == id }
                if included { selected.append(id) }
                values.wrappedValue = selected
            })
    }
}
