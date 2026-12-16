import CoreLocation
import EchoMaps
import EchoMobile
import SwiftUI

struct CaptureMapView: View {
    let photos: [URL]
    let project: CaptureProject
    let library: CaptureLibrary
    @Binding var offlineSettings: Bool
    @State private var selectedArea: CaptureAreaLabel?
    @State private var showNames = true
    @Binding var plannedTrack: PlannedTrack?
    let terrain: CaptureTerrain?
    let outputs: CaptureOutputs
    let onDelete: (URL) -> String?
    @State private var pendingDeletion: URL?
    @State private var deletionError: String?
    @State private var loadedPhotos: Set<URL> = []
    @State private var showExclusions = true
    @State private var allRegions = false
    private var layers: CaptureMapLayers { CaptureMapLayers(outputs: outputs, allRegions: allRegions) }
    private var exclusions: [ExclusionLayer] { layers.exclusions }
    @State private var located: [LocatedPhoto] = []
    @State private var selected: URL?
    @AppStorage("echo.mobile.mapStyle") private var mapStyle = MobileMapStyle.terrain
    @EnvironmentObject private var offlineMaps: OfflineFieldMapModel
    @EnvironmentObject private var mapSettings: MapboxSettings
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
    @State private var error: String?

    var body: some View {
        VStack(spacing: 0) {
            if loading {
                ProgressView("Reading photo locations…")
            } else if !mapSettings.token.hasPrefix("pk."),
                located.isEmpty && plannedTrack == nil && terrain == nil && polygon == nil && exclusions.isEmpty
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
                    scene: mapScene, showsLocation: true, labels: showNames ? areaLabels : [],
                    onArea: { selectedArea = $0 },
                    onSelect: { id in selected = located.first { $0.id.absoluteString == id }?.id }
                )
                .overlay(alignment: .bottomTrailing) { layersButton }
                .overlay(alignment: .bottomLeading) {
                    if showCameras, let selected {
                        HStack(spacing: 12) {
                            NavigationLink {
                                PhotoDetailView(url: selected, onDelete: { deletePhoto(selected) })
                            } label: {
                                CaptureThumbnail(url: selected).id(selected).frame(width: 60, height: 60)
                                    .clipShape(RoundedRectangle(cornerRadius: 8))
                            }.accessibilityLabel("Photograph & metadata")
                            Button(role: .destructive) {
                                pendingDeletion = selected
                            } label: {
                                Image(systemName: "trash.fill").font(.title3)
                                    .frame(width: 44, height: 44).contentShape(Circle())
                            }.buttonStyle(.plain).foregroundStyle(.white).shadow(color: .black, radius: 2, y: 1)
                                .accessibilityLabel("Delete photo").accessibilityIdentifier("map-delete-photo")
                        }.padding(18).padding(.bottom, 16)
                    }
                }
            }
            if let error { Text(error).font(.caption).foregroundStyle(.red).padding(6) }
        }
        .onChange(of: plannedTrack) { _, _ in
            showTrack = true
            frameLocations()
        }
        .alert(
            "Delete photo?",
            isPresented: Binding(
                get: { pendingDeletion != nil }, set: { if !$0 { pendingDeletion = nil } }
            ), presenting: pendingDeletion
        ) { photo in
            Button("Delete photo", role: .destructive) {
                deletionError = deletePhoto(photo)
            }.accessibilityIdentifier("confirm-delete-photo")
            Button("Cancel", role: .cancel) {}
        } message: { photo in
            Text("This removes \(photo.lastPathComponent) from this capture. Saved processing runs remain available.")
        }
        .alert(
            "Could not delete photo",
            isPresented: Binding(
                get: { deletionError != nil }, set: { if !$0 { deletionError = nil } }
            )
        ) {
            Button("OK") { deletionError = nil }
        } message: {
            Text(deletionError ?? "")
        }
        .sheet(item: $selectedArea) { area in
            ScrollView {
                VStack(alignment: .leading, spacing: 10) {
                    HStack {
                        Text(area.name).font(.headline)
                        Spacer()
                        Button("Close", systemImage: "xmark") { selectedArea = nil }.labelStyle(.iconOnly)
                    }
                    ForEach(area.details, id: \.self) { Text($0).font(.subheadline) }
                    Text(String(format: "%.5f, %.5f", area.coordinate.latitude, area.coordinate.longitude))
                        .font(.caption.monospacedDigit()).foregroundStyle(.secondary).textSelection(.enabled)
                }.padding(22)
            }.presentationDetents([.height(190), .medium]).presentationDragIndicator(.visible)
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
            let remaining = Set(urls)
            if let selected, !remaining.contains(selected) { self.selected = nil }
            if !loading, remaining.isSubset(of: loadedPhotos) {
                located.removeAll { !remaining.contains($0.id) }
                loadedPhotos = remaining
                return
            }
            let locations = await Task.detached {
                urls.compactMap { url in PhotoLocation.read(url).map { LocatedPhoto(url: url, location: $0) } }
            }.value
            guard !Task.isCancelled else { return }
            loadedPhotos = remaining
            located = locations
            frameLocations()
            loading = false
        }
    }

    private func deletePhoto(_ photo: URL) -> String? {
        if let failure = onDelete(photo) { return failure }
        if selected == photo { selected = nil }
        located.removeAll { $0.id == photo }
        return nil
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
        if polygon != nil || !layers.boundaries.isEmpty || !focal.isEmpty || !exclusions.isEmpty {
            MapLayerToggle("Area names", symbol: "tag", isOn: $showNames)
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

    private var areaLabels: [CaptureAreaLabel] {
        let layers = layers
        let crops = showPolygons ? layers.boundaries : []
        let filters = showFocal ? layers.focal : []
        let cropIDs = Set(crops.map(\.id))
        let filterIDs = Set(filters.map(\.id))
        let areas = crops + filters.filter { !cropIDs.contains($0.id) }
        var labels: [CaptureAreaLabel] = []
        for area in areas {
            var details: [String] = []
            if cropIDs.contains(area.id) { details.append("Processing boundary") }
            if filterIDs.contains(area.id) {
                let visible = allRegions ? outputs.outputs : outputs.active.map { [$0] } ?? outputs.outputs
                let matching = visible.flatMap(\.filters).filter { $0.enabled && $0.polygonIds.contains(area.id) }
                if matching.contains(where: { $0.kind == "geographic" && $0.polygonMode == "frustumIntersection" }) {
                    details.append("Frustum intersection")
                }
                if matching.contains(where: { $0.kind == "geographic" && $0.polygonMode != "frustumIntersection" }) {
                    details.append("Camera location filter")
                }
                if matching.contains(where: { $0.kind == "dem" }) { details.append("Terrain filter") }
            }
            let ring = area.vertices.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
            if let label = CaptureAreaLabel(id: area.id, name: area.name, ring: ring, details: details) {
                labels.append(label)
            }
        }
        if showPolygons, let polygon, !areas.contains(where: { $0.id == polygon.id }),
            let label = CaptureAreaLabel(
                id: polygon.id, name: outputs.active?.name ?? project.name,
                ring: polygon.vertices.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) },
                details: [polygon.mode == 1 ? "Processing boundary" : "Excluded boundary"])
        {
            labels.append(label)
        }
        if showExclusions {
            for layer in layers.exclusions where !hiddenExclusions.contains(layer.id) {
                for (index, shape) in layer.shapes.enumerated() {
                    if let label = CaptureAreaLabel(
                        id: "exclusion-\(layer.id)-\(index)", name: layer.name,
                        ring: shape.coordinates,
                        details: ["Image exclusion", layer.scope, layer.source].compactMap { $0 })
                    {
                        labels.append(label)
                    }
                }
            }
        }
        return labels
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
        if showPolygons, let polygon {
            let corners = polygon.vertices.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
            let color = polygon.mode == 1 ? "#30b050" : "#ff453a"
            shapes.append(MapShape(coordinates: corners, color: color))
        }
        if let terrain, showTerrain {
            let corners = terrain.corners.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
            shapes.append(MapShape(coordinates: corners, color: "#008c88", opacity: 0.06))
        }
        return MapScene(
            identity: fitIdentity,
            style: mapStyle.style,
            markers: markers, shapes: shapes)
    }

    private func frameLocations() {
        fitIdentity = UUID().uuidString
    }
}
