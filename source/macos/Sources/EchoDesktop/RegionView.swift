import EchoMaps
import SwiftUI

struct RegionView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @EnvironmentObject private var maps: MapboxSettings
    @State private var offline = false
    @State private var scope = RegionPhotoScope.included
    @State private var mode = ImagesViewMode.tiles
    @State private var search = ""
    @State private var failure: String?
    @State private var retry = 0
    @State private var focusedPhoto: String?
    @State private var fit = 0
    @State private var fitCameras = false
    @State private var showOutput = true
    @State private var showExclusions = true
    @State private var showFocal = true
    @State private var showCameras = true
    @State private var showIncluded = true
    @State private var showExcluded = true
    @State private var distance = 20.0
    @State private var showFrustums = true
    @State private var relief: RegionRelief?
    @State private var terrainError: String?
    @State private var opacity = 0.7

    private var overview: Bool { workspace.destination == .overview }
    private var artifact: ProjectArtifact { workspace.selectedProjectArtifact }
    private var project: ProjectData? { workspace.inspection?.project }
    private var preview: RegionPreview? { workspace.regionPreview }
    private var photos: [Photo] {
        preview?.photos(in: project?.images ?? [], scope: overview ? .all : scope, query: overview ? "" : search) ?? []
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text(artifact.name).font(.title2.bold()).lineLimit(1)
                Spacer()
                if let preview {
                    Text(
                        "\(preview.included.count) included · \((project?.images.count ?? 0) - preview.included.count) excluded"
                    )
                    .monospacedDigit()
                }
                Button(overview ? "Browse images" : "Overview") {
                    workspace.destination = overview ? .regionImages : .overview
                }
            }
            if let failure {
                HStack {
                    Text(failure).foregroundStyle(.red).textSelection(.enabled)
                    Button("Retry") { retry += 1 }
                }
            } else if preview == nil {
                ProgressView("Evaluating filters…").controlSize(.small)
            }
            if !overview { imageControls }
            if let project, overview || mode == .map {
                mapControls
                HStack(alignment: .top, spacing: 12) {
                    map(project: project, photos: photos)
                    if overview {
                        RegionSummary(workspace: workspace).frame(width: 218)
                    }
                }
            } else if let preview {
                grid(photos, preview: preview)
            }
        }
        .padding(16).frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .task(id: retry) {
            failure = nil
            do { try await workspace.loadRegionPreview() } catch {
                if !Task.isCancelled { failure = error.localizedDescription }
            }
        }
        .task(id: workspace.regionDEM) { await loadTerrain(workspace.regionDEM) }
        .onChange(of: overview) { _, _ in focusedPhoto = nil }
        .onChange(of: scope) { _, _ in
            focusedPhoto = nil
            fit += 1
        }
        .onChange(of: search) { _, _ in focusedPhoto = nil }
    }

    private var imageControls: some View {
        HStack {
            Picker("Images", selection: $scope) {
                ForEach(RegionPhotoScope.allCases, id: \.self) { Text($0.rawValue).tag($0) }
            }.pickerStyle(.segmented).labelsHidden().fixedSize()
            TextField("Search name, camera or set", text: $search).textFieldStyle(.roundedBorder)
            Picker("View", selection: $mode) {
                ForEach(ImagesViewMode.allCases) { Text($0.rawValue).tag($0) }
            }.pickerStyle(.segmented).labelsHidden().fixedSize()
        }
    }

    private var mapControls: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Picker("DEM", selection: $workspace.regionDEM) {
                    Text("Off").tag("")
                    ForEach(workspace.projectCatalog.demSources ?? []) { Text($0.name).tag($0.id) }
                }.frame(maxWidth: 220)
                if relief != nil {
                    Slider(value: $opacity, in: 0...1).frame(width: 90).accessibilityLabel("DEM opacity")
                }
                Spacer()
                Button("Fit cameras") {
                    fitCameras = true
                    focusedPhoto = nil
                    fit += 1
                }
                Button("Fit region") {
                    fitCameras = false
                    focusedPhoto = nil
                    fit += 1
                }
            }
            if let terrainError {
                Text(terrainError).foregroundStyle(.red).textSelection(.enabled)
            } else if let relief {
                Text(relief.caption).font(.caption).foregroundStyle(.secondary)
            } else if !workspace.regionDEM.isEmpty {
                ProgressView("Loading elevations…").controlSize(.small)
            }
        }
    }

    private func loadTerrain(_ source: String) async {
        relief = nil
        terrainError = nil
        guard !source.isEmpty else { return }
        do {
            let grid = try await workspace.regionTerrain(source: source)
            try Task.checkCancellation()
            let result = try await Task.detached(priority: .userInitiated) { try RegionRelief(grid: grid) }.value
            try Task.checkCancellation()
            relief = result
        } catch {
            if !Task.isCancelled { terrainError = error.localizedDescription }
        }
    }

    private func map(project: ProjectData, photos: [Photo]) -> some View {
        let layers = RegionLayers(project: project, artifact: artifact)
        let located = MapCameraProjector().cameras(
            photos: photos, hints: project.hints,
            reconstruction: nil, aligned: false, distance: distance)
        let cameras = located.filter { camera in
            preview?.included.contains(camera.id) == true ? showIncluded : showExcluded
        }
        let point = cameras.first { $0.id == focusedPhoto }?.position
        let positions = cameras.map {
            GpsPolygonVertex(latitude: $0.position.latitude, longitude: $0.position.longitude)
        }
        let area = (fitCameras || layers.focus.isEmpty) && !positions.isEmpty ? positions : layers.focus
        let focus = point.map { [GpsPolygonVertex(latitude: $0.latitude, longitude: $0.longitude)] } ?? area
        let shapes = (showFocal ? layers.focalShapes : []) + (showExclusions ? layers.exclusions : [])
        var image = relief?.image
        image?.opacity = opacity
        let surface = NativePhotoMap(
            cameras: cameras, identity: workspace.regionIdentity, satellite: true,
            selected: $workspace.selectedPhotoID, gpsPolygons: showOutput ? layers.output : [],
            focusVertices: focus, focusIdentity: "\(fit)-\(focusedPhoto ?? "")-\(preview != nil)",
            regionShapes: shapes, regionImage: image, includedIDs: preview?.included ?? [],
            showCameras: showCameras, showFrustums: showFrustums
        )
        return VStack(alignment: .leading, spacing: 8) {
            Group {
                if offline || !maps.token.hasPrefix("pk.") {
                    RegionPlanView(scene: surface.scene, raster: relief?.raster, selection: $workspace.selectedPhotoID)
                        .id(surface.focusIdentity)
                } else {
                    surface
                }
            }.clipShape(RoundedRectangle(cornerRadius: 9))
                .overlay(alignment: .bottomTrailing) {
                    MapLayersButton {
                        MapCameraLayers(
                            count: located.count, cameras: $showCameras,
                            frustums: $showFrustums, distance: $distance)
                        MapLayerToggle("Included images", symbol: "checkmark.circle", color: .mint, isOn: $showIncluded)
                        MapLayerToggle("Excluded images", symbol: "minus.circle", color: .red, isOn: $showExcluded)
                        if !layers.output.isEmpty {
                            MapLayerToggle(
                                "Output boundary", symbol: "pentagon", detail: artifact.name,
                                color: .green, isOn: $showOutput)
                        }
                        if !layers.focal.isEmpty {
                            MapLayerToggle(
                                "Filter polygons", symbol: "point.3.connected.trianglepath.dotted",
                                detail: layers.focal.map(\.name).joined(separator: ", "), color: .orange,
                                isOn: $showFocal)
                        }
                        if !layers.exclusions.isEmpty {
                            MapLayerToggle(
                                "Exclusion areas", symbol: "minus.circle.fill", color: .red, isOn: $showExclusions)
                        }
                        if let sources = workspace.projectCatalog.demSources, !sources.isEmpty {
                            Picker("DEM", selection: $workspace.regionDEM) {
                                Text("Off").tag("")
                                ForEach(sources) { Text($0.name).tag($0.id) }
                            }
                        }
                        if maps.token.hasPrefix("pk.") {
                            MapLayerToggle("Offline view", symbol: "square.grid.3x3", isOn: $offline)
                        }
                    }.padding(14)
                }
            HStack {
                Label("Included", systemImage: "circle.fill").foregroundStyle(.mint)
                Label("Excluded", systemImage: "circle.fill").foregroundStyle(.red)
                Text("\(located.count) mapped · \(photos.count - located.count) unlocated")
                Spacer()
                if let photo = photos.first(where: { $0.id == workspace.selectedPhotoID }) {
                    Button(photo.name) { workspace.sheet = .photo }.lineLimit(1)
                }
            }.font(.caption)
        }
    }

    @ViewBuilder
    private func grid(_ photos: [Photo], preview: RegionPreview) -> some View {
        if photos.isEmpty {
            ContentUnavailableView("No matching images", systemImage: "photo.on.rectangle")
        } else {
            ScrollView {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 180), spacing: 12)], spacing: 12) {
                    ForEach(photos) { photo in
                        PhotoTile(
                            photo: photo, workspace: workspace, regionIncluded: preview.included.contains(photo.id),
                            regionMap: {
                                workspace.selectedPhotoID = photo.id
                                focusedPhoto = photo.id
                                mode = .map
                            }
                        ) { workspace.selectedPhotoID = photo.id }
                    }
                }
            }
        }
    }
}
