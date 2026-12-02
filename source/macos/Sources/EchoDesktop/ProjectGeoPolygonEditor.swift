import SwiftUI

struct ProjectGeoPolygonEditor: View {
    @ObservedObject var workspace: WorkspaceViewModel
    let completion: (String) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var polygon = ProjectGeoPolygon(vertices: [
        GpsPolygonVertex(latitude: 0, longitude: 0),
        GpsPolygonVertex(latitude: 0, longitude: 0),
        GpsPolygonVertex(latitude: 0, longitude: 0),
    ])

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text("New geographic polygon").font(.title2.bold())
            TextField("Polygon name", text: $polygon.name)
            Text("Enter boundary corners in order. The last corner connects to the first automatically.")
                .font(.callout).foregroundStyle(.secondary)
            ScrollView {
                VStack(alignment: .leading, spacing: 8) {
                    HStack {
                        Text("Latitude").frame(maxWidth: .infinity, alignment: .leading)
                        Text("Longitude").frame(maxWidth: .infinity, alignment: .leading)
                        Spacer().frame(width: 28)
                    }.font(.caption).foregroundStyle(.secondary)
                    ForEach(polygon.vertices.indices, id: \.self) { index in
                        HStack {
                            TextField("Latitude", value: $polygon.vertices[index].latitude, format: .number)
                            TextField("Longitude", value: $polygon.vertices[index].longitude, format: .number)
                            Button {
                                polygon.vertices.remove(at: index)
                            } label: {
                                Image(systemName: "minus.circle").frame(width: 20)
                            }
                            .disabled(polygon.vertices.count <= 3).help("Remove corner")
                        }
                    }
                    Button("Add corner", systemImage: "plus") {
                        polygon.vertices.append(GpsPolygonVertex(latitude: 0, longitude: 0))
                    }
                }
            }
            Text("The polygon is saved to shared project assets and included in this artefact.")
                .font(.caption).foregroundStyle(.secondary)
            if let error = workspace.errorMessage { Text(error).foregroundStyle(.red).font(.callout) }
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }
                Button("Add polygon") {
                    var catalog = workspace.projectCatalog
                    catalog.geoPolygons.append(polygon)
                    workspace.save(catalog: catalog) {
                        completion(polygon.id)
                        dismiss()
                    }
                }
                .buttonStyle(.borderedProminent).disabled(!workspace.canEdit)
            }
        }.padding(24).frame(width: 560, height: 440)
    }
}
