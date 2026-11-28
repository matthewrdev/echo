import EchoMobile
import MapKit
import SwiftUI

struct CaptureMapView: View {
    let photos: [URL]
    let project: CaptureProject
    let library: CaptureLibrary
    @State private var located: [LocatedPhoto] = []
    @State private var selected: URL?
    @State private var mapMode = "Satellite"
    @State private var showFrustums = true
    @State private var distance = 20.0
    @State private var loading = true
    @State private var position: MapCameraPosition = .automatic
    @State private var polygon: ProcessingPolygon?
    @State private var draft: ProcessingPolygon?
    @State private var error: String?

    var body: some View {
        VStack(spacing: 0) {
            Picker("Map style", selection: $mapMode) {
                ForEach(["Road", "Satellite", "Hybrid"], id: \.self) { Text($0).tag($0) }
            }.pickerStyle(.segmented).padding(.horizontal).padding(.vertical, 6)
                .accessibilityIdentifier("capture-map-style")
            HStack(spacing: 12) {
                ForEach([-90, -45, 0, 45, 90], id: \.self) { angle in
                    HStack(spacing: 3) {
                        Circle().fill(CameraTiltPalette().color(pitch: Double(angle))).frame(width: 9, height: 9)
                        Text("\(angle)°").font(.caption2)
                    }
                }
            }
            Text("Down ← tilt → Up · Gray = unknown tilt").font(.caption2).foregroundStyle(.secondary)
            HStack {
                Toggle("Frustums", isOn: $showFrustums).toggleStyle(.button)
                Slider(value: $distance, in: 5...100).accessibilityLabel("Frustum distance")
                Text("\(Int(distance)) m").font(.caption).monospacedDigit()
                Button("Fit capture", systemImage: "arrow.up.left.and.arrow.down.right") { frameLocations() }
                    .labelStyle(.iconOnly)
            }.padding(.horizontal).padding(.vertical, 6)
            polygonControls
            if loading {
                ProgressView("Reading photo locations…")
            } else if located.isEmpty {
                ContentUnavailableView(
                    "No photo locations", systemImage: "map",
                    description: Text(
                        "Capture with location enabled or import GPS-tagged photos. All originals remain available in Workflow → Photographs."
                    ))
            } else {
                MapReader { proxy in
                    Map(position: $position, interactionModes: [.pan, .zoom, .rotate, .pitch], selection: $selected) {
                        ForEach(located) { photo in
                            let color = CameraTiltPalette().color(pitch: photo.location.pitch)
                            let corners = PhotoMapFrustum().corners(location: photo.location, distance: distance)
                            if showFrustums, !corners.isEmpty {
                                MapPolygon(coordinates: corners).foregroundStyle(
                                    color.opacity(selected == photo.id ? 0.22 : 0.07)
                                )
                                .stroke(
                                    color.opacity(selected == nil || selected == photo.id ? 0.9 : 0.25),
                                    lineWidth: selected == photo.id ? 2 : 1)
                                ForEach(corners.indices, id: \.self) { index in
                                    MapPolyline(coordinates: [photo.coordinate, corners[index]])
                                        .stroke(
                                            color.opacity(selected == nil || selected == photo.id ? 0.6 : 0.18),
                                            lineWidth: 1)
                                }
                            }
                            Annotation("", coordinate: photo.coordinate) {
                                Circle().fill(color).frame(
                                    width: selected == photo.id ? 14 : 9, height: selected == photo.id ? 14 : 9
                                )
                                .overlay { Circle().stroke(.white, lineWidth: selected == photo.id ? 2 : 0.5) }
                                .padding(5).accessibilityLabel("Photo location")
                            }.tag(photo.id)
                        }
                        if let outline = draft ?? polygon {
                            if outline.vertices.count >= 3 {
                                MapPolygon(coordinates: coordinates(outline)).foregroundStyle(.orange.opacity(0.12))
                                    .stroke(.orange, lineWidth: 2)
                            } else {
                                MapPolyline(coordinates: coordinates(outline)).stroke(.orange, lineWidth: 2)
                            }
                            ForEach(outline.vertices.indices, id: \.self) { index in
                                Annotation("Corner \(index + 1)", coordinate: coordinates(outline)[index]) {
                                    Circle().fill(.orange).frame(width: 10, height: 10)
                                }
                            }
                        }
                    }
                    .mapStyle(
                        mapMode == "Road"
                            ? .standard(elevation: .realistic)
                            : mapMode == "Hybrid" ? .hybrid(elevation: .realistic) : .imagery(elevation: .realistic)
                    )
                    .mapControls {
                        MapScaleView()
                        MapCompass()
                        MapPitchToggle()
                    }
                    .onTapGesture { point in
                        guard draft != nil, let coordinate = proxy.convert(point, from: .local),
                            abs(coordinate.latitude) <= 85
                        else { return }
                        if draft!.vertices.count < 100 {
                            draft!.vertices.append(
                                ProcessingCoordinate(latitude: coordinate.latitude, longitude: coordinate.longitude))
                        }
                    }
                }
                Text("\(located.count) located · \(photos.count - located.count) without GPS").font(.caption).padding(5)
                Text(
                    "\(located.filter { $0.location.heading != nil && $0.location.pitch != nil }.count) view frustums · projected at \(Int(distance)) m"
                )
                .font(.caption2).foregroundStyle(.secondary).accessibilityIdentifier("map-frustum-count")
                if draft == nil, let photo = located.first(where: { $0.id == selected }) {
                    NavigationLink {
                        PhotoDetailView(url: photo.url)
                    } label: {
                        HStack {
                            CaptureThumbnail(url: photo.url).frame(width: 60, height: 60).clipped()
                            VStack(alignment: .leading) {
                                Text("Photograph & metadata").font(.headline)
                                Text(photo.location.pitch.map { "Tilt \(Int($0.rounded()))°" } ?? "Tilt not recorded")
                                Text(
                                    photo.location.heading.map { "Heading \(Int($0.rounded()))° true" }
                                        ?? "Heading not recorded")
                                Text(
                                    photo.location.accuracy.map { "Reported accuracy ±\(Int($0.rounded())) m" }
                                        ?? "Accuracy not recorded")
                            }.font(.caption)
                            Spacer()
                            Image(systemName: "chevron.right")
                        }.padding(8)
                    }
                }
            }
            if let error { Text(error).font(.caption).foregroundStyle(.red).padding(6) }
        }
        .task(id: photos) {
            do { polygon = try library.processingConfiguration(in: project).polygon } catch {
                self.error = error.localizedDescription
            }
            let urls = photos
            located = await Task.detached {
                urls.compactMap { url in PhotoLocation.read(url).map { LocatedPhoto(url: url, location: $0) } }
            }.value
            frameLocations()
            loading = false
        }
    }

    private var polygonControls: some View {
        VStack(spacing: 4) {
            if let draft {
                Text("Tap map corners · \(draft.vertices.count) vertices").font(.caption)
                HStack {
                    Picker(
                        "Crop mode", selection: Binding(get: { self.draft?.mode ?? 1 }, set: { self.draft?.mode = $0 })
                    ) {
                        Text("Include").tag(1)
                        Text("Exclude").tag(0)
                    }.pickerStyle(.segmented)
                    Button("Undo", systemImage: "arrow.uturn.backward") { _ = self.draft?.vertices.popLast() }
                        .labelStyle(.iconOnly)
                    Button("Cancel") { self.draft = nil }
                    Button("Save") { savePolygon(draft) }.disabled(draft.vertices.count < 3)
                }
            } else {
                HStack {
                    Button(
                        polygon == nil ? "Draw processing polygon" : "Edit processing polygon", systemImage: "pentagon"
                    ) {
                        selected = nil
                        draft = polygon ?? ProcessingPolygon()
                    }
                    if polygon != nil { Button("Remove", role: .destructive) { savePolygon(nil) } }
                }
                if polygon != nil {
                    Text(
                        "\(polygon?.mode == 1 ? "Include" : "Exclude") this area in fusion and meshing. Photos outside it still support alignment."
                    )
                    .font(.caption2).foregroundStyle(.secondary)
                }
            }
        }.padding(.horizontal).padding(.bottom, 6)
    }

    private func coordinates(_ polygon: ProcessingPolygon) -> [CLLocationCoordinate2D] {
        polygon.vertices.map { CLLocationCoordinate2D(latitude: $0.latitude, longitude: $0.longitude) }
    }

    private func savePolygon(_ value: ProcessingPolygon?) {
        do {
            if let value { try value.validate() }
            var configuration = try library.processingConfiguration(in: project)
            configuration.polygon = value
            try library.saveProcessingConfiguration(configuration, in: project)
            polygon = value
            draft = nil
            error = nil
        } catch { self.error = error.localizedDescription }
    }

    private func frameLocations() {
        guard let first = located.first else { return }
        let latitudes = located.map { $0.location.latitude }
        let reference = first.location.longitude
        let longitudes = located.map {
            reference + ($0.location.longitude - reference + 540).truncatingRemainder(dividingBy: 360) - 180
        }
        let south = latitudes.min() ?? 0
        let north = latitudes.max() ?? 0
        let west = longitudes.min() ?? 0
        let east = longitudes.max() ?? 0
        position = .region(
            MKCoordinateRegion(
                center: CLLocationCoordinate2D(
                    latitude: (south + north) / 2,
                    longitude: ((west + east) / 2 + 540).truncatingRemainder(dividingBy: 360) - 180),
                span: MKCoordinateSpan(
                    latitudeDelta: max(0.002, (north - south) * 1.5), longitudeDelta: max(0.002, (east - west) * 1.5))))
    }
}
