import EchoMobile
import SwiftUI

struct SharedFilterEditor: View {
    @Binding var filter: SharedFilter
    let catalog: CaptureOutputs

    var body: some View {
        Toggle("Enabled", isOn: $filter.enabled)
        if filter.kind == "excludeArea" {
            if let boundary = filter.boundary {
                Text(boundary.name)
                Text("\(boundary.source) · \(boundary.retrieved)").font(.caption)
            }
            ForEach(catalog.polygons.filter { filter.polygonIds.contains($0.id) }) { polygon in
                Text(polygon.name)
            }
            Text(filter.imageSets.isEmpty ? "All images" : filter.imageSets.joined(separator: ", "))
            Text("Camera GPS · \((filter.bufferMetres ?? 0).formatted()) m buffer")
            Text("Edit areas and image sets on the Mac.").font(.caption)
        } else if filter.kind == "imageSet" {
            ForEach(Array(Set((catalog.baseline?.imageSets ?? []) + filter.imageSets)).sorted(), id: \.self) { name in
                Toggle(name, isOn: membership($filter.imageSets, name))
            }
        } else {
            ForEach(catalog.polygons) { polygon in
                Toggle(polygon.name, isOn: membership($filter.polygonIds, polygon.id))
            }
            if filter.kind == "clip" {
                Picker("Clip output", selection: $filter.polygonMode) {
                    Text("Keep inside").tag("include")
                    Text("Cut out").tag("exclude")
                }
            } else if filter.kind == "geographic" {
                Picker("Test", selection: $filter.polygonMode) {
                    Text("Camera location").tag("cameraLocation")
                    Text("Frustum intersection").tag("frustumIntersection")
                }
            } else {
                let sources = catalog.baseline?.demNames ?? [:]
                Picker("Elevation source", selection: $filter.demSourceId) {
                    ForEach(sources.keys.sorted(), id: \.self) { id in Text(sources[id] ?? id).tag(Optional(id)) }
                }
                LabeledContent("Clearance (m)") {
                    TextField("Clearance", value: $filter.clearanceMetres, format: .number)
                }
            }
            if filter.kind != "clip" {
                LabeledContent("Range (m)") {
                    TextField("Range", value: $filter.rangeMetres, format: .number)
                }
            }
        }
    }

    private func membership(_ values: Binding<[String]>, _ id: String) -> Binding<Bool> {
        Binding(
            get: { values.wrappedValue.contains(id) },
            set: { include in
                values.wrappedValue.removeAll { $0 == id }
                if include { values.wrappedValue.append(id) }
            })
    }
}
