import MapKit
import SwiftUI

struct ProjectPolygonMapEditor: View {
    @Binding var polygon: ProjectGeoPolygon
    let context: ProjectPolygonMapContext
    let identity: String
    @Binding var cameraOpacity: Double
    @State private var drawing = false
    @State private var showOtherPolygons = false
    @State private var satellite = true
    @State private var focusRevision = 0
    private let geometry = ProjectPolygonGeometry()

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Toggle("Draw corners", isOn: $drawing).toggleStyle(.button)
                Button("Undo corner") { _ = polygon.vertices.popLast() }.disabled(polygon.vertices.isEmpty)
                Button("Redraw") {
                    polygon.vertices.removeAll()
                    drawing = true
                }.disabled(polygon.vertices.isEmpty)
                Spacer()
                Toggle("Other polygons", isOn: $showOtherPolygons).toggleStyle(.button).help("Show nearby polygons")
                Button("Fit area") { focusRevision += 1 }
                Toggle("Satellite", isOn: $satellite).toggleStyle(.button)
            }.controlSize(.small)
            if drawing {
                Text("Click the map to add corners. Drag to pan and scroll to zoom.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            NativePhotoMap(
                cameras: context.cameras, identity: identity, satellite: satellite,
                selected: .constant(nil),
                singleSelection: { _ in }, pickLocation: drawing ? addCorner : nil,
                gpsPolygons: showOtherPolygons
                    ? context.allAreas.filter { $0.id != polygon.id && geometry.isValid($0.vertices) } : [],
                gpsDraft: GpsPolygon(id: polygon.id, mode: .include, vertices: polygon.vertices),
                focusVertices: geometry.focus(polygon: polygon, areas: context.areas, cameras: context.cameras),
                focusIdentity: "\(polygon.id):\(focusRevision)", cameraOpacity: cameraOpacity, controlBottomInset: 16
            )
            .frame(maxWidth: .infinity, minHeight: 220, maxHeight: .infinity).clipShape(
                RoundedRectangle(cornerRadius: 8)
            )
            .accessibilityIdentifier("project.polygonMap")
            HStack {
                Text("\(polygon.vertices.count) corners")
                if !geometry.isValid(polygon.vertices) {
                    Text("Draw at least three corners enclosing an area before saving.")
                }
                if !context.cameras.isEmpty {
                    Spacer()
                    CameraOpacitySlider(opacity: $cameraOpacity)
                }
            }.font(.caption).foregroundStyle(.secondary)
            if context.cameras.isEmpty && geometry.focus(polygon: polygon, areas: context.areas, cameras: []).isEmpty {
                Text("No project GPS or saved area is available. Pan and zoom the map to your location.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            DisclosureGroup("Name and coordinates") {
                TextField("Polygon name", text: $polygon.name)
                ScrollView {
                    ForEach(polygon.vertices.indices, id: \.self) { index in
                        HStack {
                            Text("\(index + 1)").frame(width: 20)
                            TextField("Latitude", value: $polygon.vertices[index].latitude, format: .number)
                            TextField("Longitude", value: $polygon.vertices[index].longitude, format: .number)
                            Button("Remove") { polygon.vertices.remove(at: index) }
                        }
                    }
                }.frame(maxHeight: 100)
            }.font(.caption)
        }
        .onAppear { drawing = !geometry.isValid(polygon.vertices) }
        .onChange(of: polygon.id) { _, _ in drawing = !geometry.isValid(polygon.vertices) }
    }

    private func addCorner(_ coordinate: CLLocationCoordinate2D) {
        guard coordinate.latitude.isFinite, coordinate.longitude.isFinite, abs(coordinate.latitude) <= 85 else {
            return
        }
        let vertex = GpsPolygonVertex(latitude: coordinate.latitude, longitude: coordinate.longitude)
        guard !polygon.vertices.contains(vertex) else { return }
        polygon.vertices.append(vertex)
    }
}
