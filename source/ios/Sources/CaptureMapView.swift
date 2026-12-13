import CoreLocation
import EchoMaps
import EchoMobile
import SwiftUI

struct CaptureMapView: View {
    let photos: [URL]
    let project: CaptureProject
    let library: CaptureLibrary
    @State private var located: [LocatedPhoto] = []
    @State private var selected: URL?
    @AppStorage("echo.mobile.mapStyle") private var mapStyle = MobileMapStyle.terrain
    @EnvironmentObject private var offlineMaps: OfflineFieldMapModel
    @EnvironmentObject private var mapSettings: MapboxSettings
    @State private var offlineSettings = false
    @State private var frustumSettings = false
    @State private var showFrustums = true
    @State private var distance = 20.0
    @State private var loading = true
    @State private var fitIdentity = UUID().uuidString
    @State private var polygon: ProcessingPolygon?
    @State private var draft: ProcessingPolygon?
    @State private var error: String?

    var body: some View {
        VStack(spacing: 0) {
            if loading {
                ProgressView("Reading photo locations…")
            } else if located.isEmpty {
                ContentUnavailableView(
                    "No photo locations", systemImage: "map",
                    description: Text(
                        "Capture with location enabled or import GPS-tagged photos. Your originals are available in Photos."
                    ))
            } else if !mapSettings.token.hasPrefix("pk.") {
                MapboxMap(scene: mapScene)
            } else if !offlineMaps.ready {
                ProgressView("Preparing map…")
            } else {
                OfflineFieldMapCanvas(
                    scene: mapScene,
                    onSelect: { id in
                        if draft == nil { selected = located.first { $0.id.absoluteString == id }?.id }
                    },
                    onPick: { coordinate in
                        if let count = draft?.vertices.count, count < 100 {
                            draft?.vertices.append(
                                ProcessingCoordinate(latitude: coordinate.latitude, longitude: coordinate.longitude))
                        }
                    }
                )
                .overlay(alignment: .bottomTrailing) {
                    VStack(spacing: 10) {
                        if draft != nil {
                            polygonControls
                        } else {
                            MapStyleButton(style: $mapStyle)
                            Button("Offline download", systemImage: "arrow.down.circle") { offlineSettings = true }
                            Button("Camera frustums", systemImage: "viewfinder") { frustumSettings = true }
                                .accessibilityIdentifier("map-frustum-settings")
                            Button("Fit capture", systemImage: "arrow.up.left.and.arrow.down.right") {
                                frameLocations()
                            }
                            Button(
                                polygon == nil ? "Draw processing polygon" : "Edit processing polygon",
                                systemImage: "pencil"
                            ) {
                                selected = nil
                                draft = polygon ?? ProcessingPolygon()
                            }.accessibilityIdentifier("map-edit-polygon")
                        }
                    }.labelStyle(.iconOnly).buttonStyle(.bordered).buttonBorderShape(.circle)
                        .controlSize(.large).padding(8).background(
                            .regularMaterial, in: RoundedRectangle(cornerRadius: 24)
                        )
                        .padding(.trailing, 12).padding(.bottom, 34)
                }
                Text("\(located.count) located · \(photos.count - located.count) without GPS").font(.caption).padding(5)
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
        .sheet(isPresented: $offlineSettings) {
            OfflineFieldMapView(scene: mapScene, regionID: offlineRegionID)
                .presentationDetents([.medium]).presentationDragIndicator(.visible)
        }
        .onChange(of: mapSettings.token) { _, token in
            offlineMaps.configure(token: token, regionID: offlineRegionID)
        }
        .onAppear {
            offlineMaps.configure(
                token: mapSettings.token, regionID: offlineRegionID)
        }
        .sheet(isPresented: $frustumSettings) {
            NavigationStack {
                Form {
                    Toggle("Show camera frustums", isOn: $showFrustums)
                    Section("Projection distance") {
                        Slider(value: $distance, in: 5...100).accessibilityLabel("Frustum distance")
                        Text("\(Int(distance)) metres")
                    }
                    Section("Camera tilt") {
                        HStack {
                            ForEach([-90, -45, 0, 45, 90], id: \.self) { angle in
                                VStack {
                                    Circle().fill(CameraTiltPalette().color(pitch: Double(angle))).frame(
                                        width: 12, height: 12)
                                    Text("\(angle)°").font(.caption)
                                }.frame(maxWidth: .infinity)
                            }
                        }
                        Text("Down ← tilt → Up · Gray = unknown tilt").font(.caption)
                    }
                }.navigationTitle("Camera frustums").navigationBarTitleDisplayMode(.inline)
                    .toolbar { Button("Done") { frustumSettings = false } }
            }.presentationDetents([.medium])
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

    private var offlineRegionID: String {
        "capture-" + project.id.uuidString + (mapStyle == .terrain ? "" : "-" + mapScene.style)
    }

    private var polygonControls: some View {
        VStack(alignment: .leading, spacing: 8) {
            if let draft {
                VStack(spacing: 8) {
                    Button("Cancel polygon", systemImage: "xmark") { self.draft = nil }
                        .accessibilityIdentifier("map-polygon-cancel")
                    Button("Save polygon", systemImage: "checkmark") { savePolygon(draft) }
                        .disabled(draft.vertices.count < 3)
                        .accessibilityIdentifier("map-polygon-save")
                    Button("Undo vertex", systemImage: "arrow.uturn.backward") {
                        _ = self.draft?.vertices.popLast()
                    }.disabled(draft.vertices.isEmpty)
                    if polygon != nil {
                        Button("Remove polygon", systemImage: "trash", role: .destructive) { savePolygon(nil) }
                    }
                }
                .labelStyle(.iconOnly).buttonStyle(.bordered).controlSize(.large)
                Picker(
                    "Crop mode", selection: Binding(get: { self.draft?.mode ?? 1 }, set: { self.draft?.mode = $0 })
                ) {
                    Text("Include").tag(1)
                    Text("Exclude").tag(0)
                }.pickerStyle(.segmented).frame(width: 180)
                Text("Tap map corners · \(draft.vertices.count) vertices").font(.caption)
            }
        }.padding(8).background(.regularMaterial, in: RoundedRectangle(cornerRadius: 14))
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

    private var mapScene: MapScene {
        var markers: [MapMarker] = []
        var shapes: [MapShape] = []
        for photo in located {
            let color = MapColor().hex(CameraTiltPalette().color(pitch: photo.location.pitch))
            let position = MapCoordinate(latitude: photo.location.latitude, longitude: photo.location.longitude)
            markers.append(
                MapMarker(
                    id: photo.id.absoluteString, coordinate: position, color: color, selected: selected == photo.id))
            if showFrustums {
                let corners = PhotoMapFrustum().corners(location: photo.location, distance: distance)
                    .map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
                shapes.append(MapShape(coordinates: corners, color: color, opacity: selected == photo.id ? 0.22 : 0.07))
                for corner in corners {
                    shapes.append(MapShape(coordinates: [position, corner], color: color, closed: false))
                }
            }
        }
        if let polygon = draft ?? polygon {
            let corners = polygon.vertices.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
            let color = polygon.mode == 1 ? "#30b050" : "#ff453a"
            shapes.append(MapShape(coordinates: corners, color: color))
            for (index, corner) in corners.enumerated() {
                markers.append(MapMarker(id: "corner-\(index)", coordinate: corner, color: color))
            }
        }
        return MapScene(
            identity: fitIdentity,
            style: mapStyle.style,
            markers: markers, shapes: shapes, picking: draft != nil)
    }

    private func frameLocations() { fitIdentity = UUID().uuidString }
}
