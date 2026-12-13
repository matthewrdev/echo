import CoreLocation
import EchoMaps
import EchoQuickTransfer
import SwiftUI

struct DronePhotoFilterView: View {
    @ObservedObject var model: DroneImportModel
    @Environment(\.dismiss) private var dismiss
    @AppStorage("echo.mobile.mapStyle") private var mapStyle = MobileMapStyle.terrain
    @State private var useDates: Bool
    @State private var start: Date
    @State private var end: Date
    @State private var center: QuickTransferPhotoLocation?
    @State private var radius: Double
    @State private var mapCenter: QuickTransferPhotoLocation?
    @State private var focus: [MapCoordinate] = []
    @State private var fitIdentity = UUID().uuidString

    init(model: DroneImportModel) {
        self.model = model
        let filter = model.filter
        _useDates = State(initialValue: filter.start != nil || filter.end != nil)
        _start = State(initialValue: filter.start ?? model.photos.compactMap(\.capturedAt).min() ?? .now)
        _end = State(initialValue: filter.end ?? model.photos.compactMap(\.capturedAt).max() ?? .now)
        _center = State(initialValue: filter.center)
        _radius = State(initialValue: filter.radiusMeters)
    }

    var body: some View {
        NavigationStack {
            Form {
                Section("Capture time") {
                    Toggle("Filter by time range", isOn: $useDates)
                    if useDates {
                        DatePicker("From", selection: $start, displayedComponents: [.date, .hourAndMinute])
                        DatePicker("To", selection: $end, in: start..., displayedComponents: [.date, .hourAndMinute])
                        if end < start { Text("The end must be after the start.").foregroundStyle(.red) }
                        Text("Uses the capture times reported by the drone. Photos without a time are excluded.")
                            .font(.caption).foregroundStyle(.secondary)
                    }
                }
                Section("GPS location") {
                    Button(model.locationChecks.isEmpty ? "Read photo locations" : "Refresh photo locations") {
                        model.prepareLocations()
                    }.disabled(model.busy).accessibilityIdentifier("drone-read-locations")
                    if model.busy {
                        ProgressView(model.status)
                        Button("Stop reading", role: .cancel) { model.cancel() }
                    }
                    Text(
                        "\(model.locations.count) locations found · \(model.locationChecks.count) of \(model.photos.count) checked"
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    if !model.locationFailures.isEmpty {
                        Text("\(model.locationFailures.count) locations could not be read. Refresh to retry.")
                            .font(.caption).foregroundStyle(.secondary)
                    }
                    Text(
                        "Reads image metadata from the drone. Photos without readable GPS are excluded when a location filter is active."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    if !model.locations.isEmpty || center != nil {
                        Menu("Center on a photo") {
                            ForEach(model.photos.filter { model.locations[$0.id] != nil }) { photo in
                                Button(photo.name) {
                                    guard let location = model.locations[photo.id] else { return }
                                    center = location
                                    mapCenter = location
                                    focus = MapCoordinate(latitude: location.latitude, longitude: location.longitude)
                                        .circle(radius: radius * 2)
                                    fitIdentity = UUID().uuidString
                                }
                            }
                        }
                        locationMap
                        Button("Use map center") { center = mapCenter }.disabled(mapCenter == nil || model.busy)
                        Picker("Within", selection: $radius) {
                            Text("100 m").tag(100.0)
                            Text("500 m").tag(500.0)
                            Text("1 km").tag(1000.0)
                            Text("5 km").tag(5000.0)
                            Text("10 km").tag(10000.0)
                            Text("50 km").tag(50000.0)
                        }
                        if let center {
                            Text(
                                "Center: \(center.latitude.formatted(.number.precision(.fractionLength(5)))), \(center.longitude.formatted(.number.precision(.fractionLength(5))))"
                            )
                            .font(.caption).foregroundStyle(.secondary)
                            Button("Remove location filter") { self.center = nil }
                        } else {
                            Text("Move the map, then choose Use map center.").font(.caption).foregroundStyle(.secondary)
                        }
                    }
                }
                Section {
                    Button("Reset filters") {
                        useDates = false
                        center = nil
                    }
                    Text("Applying different filters clears the current photo selection.").font(.caption)
                        .foregroundStyle(.secondary)
                }
            }
            .navigationTitle("Filter photos").navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Apply") {
                        model.applyFilter(
                            QuickTransferPhotoFilter(
                                start: useDates ? start : nil, end: useDates ? end : nil,
                                center: center, radiusMeters: radius))
                        dismiss()
                    }.disabled(model.busy || (useDates && end < start)).accessibilityIdentifier("drone-apply-filters")
                }
            }
        }
    }

    private var locationMap: some View {
        MapboxMap(
            scene: MapScene(
                identity: fitIdentity, style: mapStyle.style, markers: markers, shapes: filterShapes, focus: focus)
        ) {
            event in
            if event.kind == "center", let coordinate = event.coordinate {
                mapCenter = QuickTransferPhotoLocation(latitude: coordinate.latitude, longitude: coordinate.longitude)
            }
        }
        .frame(height: 240)
        .overlay(alignment: .bottomTrailing) { MapStyleButton(style: $mapStyle).padding(10).padding(.bottom, 30) }
        .overlay { Image(systemName: "plus").font(.title).foregroundStyle(.primary).allowsHitTesting(false) }
        .accessibilityLabel("Photo locations. Move the map to choose a filter center.")
    }

    private var markers: [MapMarker] {
        model.photos.compactMap { photo in
            guard let location = model.locations[photo.id] else { return nil }
            return MapMarker(
                id: String(describing: photo.id),
                coordinate: MapCoordinate(latitude: location.latitude, longitude: location.longitude))
        }
    }

    private var filterShapes: [MapShape] {
        guard let center else { return [] }
        return [
            MapShape(
                coordinates: MapCoordinate(latitude: center.latitude, longitude: center.longitude).circle(
                    radius: radius), color: "#3285f5")
        ]
    }
}
