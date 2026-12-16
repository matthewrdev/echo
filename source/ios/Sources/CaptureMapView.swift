import CoreLocation
import EchoMaps
import EchoMobile
import SwiftUI

struct CaptureMapView: View {
    let photos: [URL]
    let project: CaptureProject
    let library: CaptureLibrary
    @ObservedObject var location: CaptureLocationService
    @State private var following = false
    @State private var position: MapCoordinate?
    @Binding var plannedTrack: PlannedTrack?
    let terrain: CaptureTerrain?
    let outputs: CaptureOutputs
    @State private var showExclusions = true
    @State private var allRegions = false
    private var layers: CaptureMapLayers { CaptureMapLayers(outputs: outputs, allRegions: allRegions) }
    private var exclusions: [ExclusionLayer] { layers.exclusions }
    @State private var located: [LocatedPhoto] = []
    @State private var selected: URL?
    @AppStorage("echo.mobile.mapStyle") private var mapStyle = MobileMapStyle.terrain
    @EnvironmentObject private var offlineMaps: OfflineFieldMapModel
    @EnvironmentObject private var mapSettings: MapboxSettings
    @State private var offlineSettings = false
    @State private var showCameras = true
    @State private var showTrack = true
    @State private var showTerrain = true
    @State private var showPolygons = true
    @State private var showFocal = true
    @State private var hiddenExclusions: Set<String> = []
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
            } else if located.isEmpty && plannedTrack == nil && terrain == nil && polygon == nil && exclusions.isEmpty
                && boundaries.isEmpty && focal.isEmpty
            {
                ContentUnavailableView(
                    "No photo locations", systemImage: "map",
                    description: Text(
                        "Capture with location enabled or import GPS-tagged photos. Your originals are available in Photos."
                    )
                )
                .overlay(alignment: .bottomTrailing) { layersButton }
            } else if !mapSettings.token.hasPrefix("pk.") {
                MapboxMap(scene: mapScene).overlay(alignment: .bottomTrailing) { layersButton }
            } else if !offlineMaps.ready {
                ProgressView("Preparing map…")
            } else {
                OfflineFieldMapCanvas(
                    scene: liveScene,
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
                            if plannedTrack != nil, showTrack { followControl }
                            Button("Offline download", systemImage: "arrow.down.circle") { offlineSettings = true }
                                .frame(width: 48, height: 48)
                            Button(
                                polygon == nil ? "Draw processing polygon" : "Edit processing polygon",
                                systemImage: "pencil"
                            ) {
                                selected = nil
                                draft = polygon ?? ProcessingPolygon()
                            }.frame(width: 48, height: 48).accessibilityIdentifier("map-edit-polygon")
                        }
                    }.labelStyle(.iconOnly).buttonStyle(.plain)
                        .font(.title2.bold()).foregroundStyle(.white)
                        .shadow(color: .black, radius: 2, y: 1)
                        .padding(.trailing, 18).padding(.bottom, draft == nil ? 96 : 34)
                }
                .overlay(alignment: .bottomTrailing) {
                    if draft == nil { layersButton }
                }
                .overlay(alignment: .bottomLeading) {
                    if draft == nil, showCameras, let selected {
                        NavigationLink {
                            PhotoDetailView(url: selected)
                        } label: {
                            CaptureThumbnail(url: selected).frame(width: 60, height: 60).clipShape(
                                RoundedRectangle(cornerRadius: 8))
                        }.accessibilityLabel("Photograph & metadata").padding(18).padding(.bottom, 16)
                    }
                }
            }
            if let error { Text(error).font(.caption).foregroundStyle(.red).padding(6) }
        }
        .onChange(of: plannedTrack) { _, _ in
            following = false
            showTrack = true
            frameLocations()
        }
        .sheet(isPresented: $offlineSettings) {
            OfflineFieldMapView(scene: captureScene, regionID: offlineRegionID)
                .presentationDetents([.medium]).presentationDragIndicator(.visible)
        }
        .onChange(of: mapSettings.token) { _, token in
            offlineMaps.configure(token: token, regionID: offlineRegionID)
        }
        .onAppear {
            offlineMaps.configure(
                token: mapSettings.token, regionID: offlineRegionID)
        }
        .onChange(of: showCameras) { _, visible in if !visible { selected = nil } }
        .onChange(of: allRegions) { _, _ in
            following = false
            frameLocations()
        }
        .onChange(of: outputs.lastSync) { _, _ in
            polygon = try? library.processingConfiguration(in: project).polygon
            frameLocations()
        }
        .onChange(of: outputs.activeID) { _, _ in
            polygon = try? library.processingConfiguration(in: project).polygon
            frameLocations()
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

    private var boundaries: [SharedPolygon] {
        layers.boundaries.filter { $0.id != polygon?.id }
    }

    private var focal: [SharedPolygon] { layers.focal }

    private var layersButton: some View {
        MapLayersButton { layerControls }.padding(.trailing, 18).padding(.bottom, 34)
    }

    @ViewBuilder private var layerControls: some View {
        Picker("Base map", selection: $mapStyle) {
            Text("Terrain").tag(MobileMapStyle.terrain)
            Text("Default").tag(MobileMapStyle.standard)
            Text("Satellite").tag(MobileMapStyle.satellite)
        }.pickerStyle(.segmented).padding(.bottom, 4)
        MapCameraLayers(count: located.count, cameras: $showCameras, frustums: $showFrustums, distance: $distance)
        if showCameras || showFrustums {
            HStack {
                ForEach([-90, -45, 0, 45, 90], id: \.self) { angle in
                    VStack {
                        Circle().fill(CameraTiltPalette().color(pitch: Double(angle))).frame(width: 12, height: 12)
                        Text("\(angle)°").font(.caption)
                    }.frame(maxWidth: .infinity)
                }
            }
            Text("Down ← tilt → Up · Gray = unknown tilt").font(.caption).foregroundStyle(.secondary)
        }
        if let active = outputs.active, outputs.outputs.count > 1 || !outputs.polygons.isEmpty {
            MapLayerToggle("All regions", symbol: "map", detail: allRegions ? nil : active.name, isOn: $allRegions)
        }
        if outputs.baseline == nil && outputs.polygons.isEmpty {
            Text("Sync with Echo on Mac to load project boundaries and filters.").font(.caption)
        }
        PlannedTrackControls(
            directory: library.imagesDirectory(for: project).deletingLastPathComponent(), track: $plannedTrack)
        if let plannedTrack {
            if following {
                if let position {
                    let point = FlightCoordinate(latitude: position.latitude, longitude: position.longitude)
                    Text("~\(Int(plannedTrack.distance(from: point).rounded())) m to track")
                }
                Text(location.status)
            }
            MapLayerToggle(
                "Planned track", symbol: "point.topleft.down.to.point.bottomright.curvepath",
                detail: plannedTrack.name, isOn: $showTrack)
        }
        if polygon != nil || !boundaries.isEmpty {
            MapLayerToggle(
                "Processing boundaries", symbol: "pentagon", detail: allRegions ? nil : outputs.active?.name,
                color: .green, isOn: $showPolygons)
        }
        if !focal.isEmpty {
            MapLayerToggle(
                "Filter polygons", symbol: "point.3.connected.trianglepath.dotted",
                detail: focal.count > 3 ? "\(focal.count) polygons" : focal.map(\.name).joined(separator: ", "),
                color: .orange, isOn: $showFocal)
        }
        if let terrain {
            MapLayerToggle("DEM coverage", symbol: "mountain.2", detail: terrain.name, color: .teal, isOn: $showTerrain)
            if !terrain.attribution.isEmpty { Text(terrain.attribution).font(.caption) }
        }
        if !exclusions.isEmpty {
            MapLayerToggle("Exclusion areas", symbol: "minus.circle.fill", color: .red, isOn: $showExclusions)
                .accessibilityIdentifier("map-exclusions")
            if showExclusions {
                ForEach(exclusions) { layer in
                    MapLayerToggle(
                        layer.name, symbol: "square.dashed",
                        detail: [layer.scope, layer.source].compactMap { $0 }.joined(separator: " · "),
                        color: .red,
                        isOn: Binding(
                            get: { !hiddenExclusions.contains(layer.id) },
                            set: { visible in
                                if visible {
                                    hiddenExclusions.remove(layer.id)
                                } else {
                                    hiddenExclusions.insert(layer.id)
                                }
                            }))
                }
                Text("Shading omits buffers. This is an image filter, not flight clearance.").font(.caption)
            }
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
            }
        }
    }

    private func savePolygon(_ value: ProcessingPolygon?) {
        do {
            if let value { try value.validate() }
            var configuration = try library.processingConfiguration(in: project)
            configuration.polygon = value
            try library.saveProcessingConfiguration(configuration, in: project)
            showPolygons = true
            polygon = value
            draft = nil
            error = nil
        } catch { self.error = error.localizedDescription }
    }

    private var followControl: some View {
        Button(following ? "Stop following" : "Follow track", systemImage: following ? "location.fill" : "location") {
            following.toggle()
        }
        .frame(width: 48, height: 48)
        .accessibilityIdentifier("follow-planned-track")
        .onDisappear { following = false }
        .task(id: following) {
            guard following else { return }
            location.start()
            defer {
                location.stop()
                position = nil
            }
            while !Task.isCancelled {
                let next = location.snapshot().map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
                if position != next {
                    position = next
                    frameLocations()
                }
                do { try await Task.sleep(for: .seconds(1)) } catch { return }
            }
        }
    }

    private var liveScene: MapScene {
        var scene = mapScene
        if following, let position {
            scene.markers.append(MapMarker(id: "live-position", coordinate: position, color: "#f97316", selected: true))
            scene.focus = position.circle(radius: 100)
        }
        return scene
    }

    private var mapScene: MapScene {
        var scene = captureScene
        let regions = (showPolygons ? boundaries : []) + (showFocal ? focal : [])
        let vertices = regions.flatMap(\.vertices) + (showPolygons ? polygon?.vertices ?? [] : [])
        if !vertices.isEmpty {
            scene.focus = vertices.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
        } else {
            scene.focus = scene.markers.map(\.coordinate) + scene.shapes.flatMap(\.coordinates)
        }
        if showExclusions {
            let areas = exclusions.filter { !hiddenExclusions.contains($0.id) }.flatMap(\.shapes)
            scene.shapes.insert(contentsOf: areas, at: 0)
        }
        return scene
    }

    private var captureScene: MapScene {
        var markers: [MapMarker] = []
        var shapes = showTrack ? (plannedTrack?.shapes ?? []) : []
        for photo in located where showCameras || showFrustums {
            let color = MapColor().hex(CameraTiltPalette().color(pitch: photo.location.pitch))
            let position = MapCoordinate(latitude: photo.location.latitude, longitude: photo.location.longitude)
            if showCameras {
                markers.append(
                    MapMarker(
                        id: photo.id.absoluteString, coordinate: position, color: color, selected: selected == photo.id)
                )
            }
            if showFrustums {
                let corners = PhotoMapFrustum().corners(location: photo.location, distance: distance)
                    .map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
                shapes.append(MapShape(coordinates: corners, color: color, opacity: selected == photo.id ? 0.22 : 0.07))
                for corner in corners {
                    shapes.append(MapShape(coordinates: [position, corner], color: color, closed: false))
                }
            }
        }
        if showFocal {
            shapes += focal.map { area in
                MapShape(
                    coordinates: area.vertices.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) },
                    color: "#ffb431", lineWidth: 6)
            }
        }
        if showPolygons {
            shapes += boundaries.map { area in
                MapShape(
                    coordinates: area.vertices.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) },
                    color: "#30b050")
            }
        }
        if let polygon = draft ?? (showPolygons ? polygon : nil) {
            let corners = polygon.vertices.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
            let color = polygon.mode == 1 ? "#30b050" : "#ff453a"
            shapes.append(MapShape(coordinates: corners, color: color))
            for (index, corner) in corners.enumerated() {
                markers.append(MapMarker(id: "corner-\(index)", coordinate: corner, color: color))
            }
        }
        if let terrain, showTerrain {
            let corners = terrain.corners.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
            shapes.append(MapShape(coordinates: corners, color: "#008c88", opacity: 0.06))
        }
        return MapScene(
            identity: fitIdentity,
            style: mapStyle.style,
            markers: markers, shapes: shapes, picking: draft != nil)
    }

    private func frameLocations() {
        fitIdentity = UUID().uuidString
    }
}
