import EchoMaps
import EchoMobile
import MapKit
import SwiftUI

struct PhotoMapView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @StateObject private var controller = CanvasViewportController()
    @State private var layer = PhotoMapLayer.satellite
    @State private var showCameras = true
    @State private var showFrustums = true
    @State private var showTrack = true
    @State private var showPolygons = true
    @State private var distance = 20.0
    @State private var boxed: Set<String> = []
    @State private var draft: GpsPolygon?
    @State private var plannedTrack: PlannedTrack?
    @State private var trackError: String?
    @State private var trackIdentity = UUID()
    private let projector = MapCameraProjector()

    private var cameras: [MapCamera] {
        projector.cameras(
            photos: workspace.filteredPhotos, hints: workspace.inspection?.project.hints ?? [],
            reconstruction: nil, aligned: false, distance: distance)
    }

    private var polygons: [GpsPolygon] { workspace.inspection?.project.settings.gpsPolygons ?? [] }

    var body: some View {
        let cameras = cameras
        return VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 12) {
                ForEach([-90, -45, 0, 45, 90], id: \.self) { angle in
                    HStack(spacing: 4) {
                        Circle().fill(Color(nsColor: CameraTiltPalette().color(pitch: Double(angle)))).frame(
                            width: 10, height: 10)
                        Text("\(angle)°").font(.caption)
                    }
                }
                Text("Down ← tilt → Up · Scroll to zoom · Drag to pan · Shift-drag to select")
                    .font(.caption).foregroundStyle(.secondary)
            }
            PlannedTrackControls(directory: URL(fileURLWithPath: workspace.root), track: $plannedTrack)
                .disabled(!workspace.canEdit)
            if let trackError { Text(trackError).foregroundStyle(.red) }
            GpsPolygonEditor(polygons: polygons, canEdit: workspace.canEdit, draft: $draft) { updated in
                workspace.save(gpsPolygons: updated) { draft = nil }
            }
            mapSurface(cameras)
            let selected = cameras.map(\.photo).filter { boxed.contains($0.id) }
            if !selected.isEmpty {
                selectionActions(selected)
            } else if let selected = cameras.first(where: { $0.id == workspace.selectedPhotoID }) {
                HStack {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(
                            "\(selected.photo.name) · \(selected.source) · tilt \(selected.pitchDegrees.map { $0.formatted(.number.precision(.fractionLength(1))) + "°" } ?? "unknown")"
                        ).font(.caption).lineLimit(1).truncationMode(.middle)
                        Text(
                            String(
                                format: "Latitude %.8f · Longitude %.8f", selected.position.latitude,
                                selected.position.longitude)
                        )
                        .font(.caption).textSelection(.enabled)
                    }
                    Button("Copy coordinates", systemImage: "doc.on.doc") {
                        workspace.copyText(
                            String(format: "%.8f, %.8f", selected.position.latitude, selected.position.longitude))
                    }
                    .labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain).help("Copy coordinates")
                }
            }
        }
        .onAppear(perform: loadTrack)
        .onChange(of: workspace.inspection?.project.revision) { _, _ in loadTrack() }
        .onChange(of: plannedTrack) { _, _ in
            trackIdentity = UUID()
            trackError = nil
        }
        .onChange(of: showCameras) { _, visible in
            if !visible { selectOne(nil) }
        }
        .onChange(of: cameras.map(\.id)) { _, visible in boxed.formIntersection(visible) }
        .onChange(of: workspace.root) { _, _ in
            loadTrack()
            boxed.removeAll()
            draft = nil
        }
        .onChange(of: draft?.id) { _, id in
            if id != nil {
                if layer == .offline { layer = .satellite }
                selectOne(nil)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    private func loadTrack() {
        plannedTrack = nil
        trackError = nil
        guard !workspace.root.isEmpty else { return }
        do {
            plannedTrack = try PlannedTrackStore(directory: URL(fileURLWithPath: workspace.root)).load()
        } catch { trackError = error.localizedDescription }
    }

    private var mapIdentity: String {
        workspace.root + trackIdentity.uuidString
    }

    private func mapSurface(_ cameras: [MapCamera]) -> some View {
        Group {
            let empty = cameras.isEmpty && polygons.isEmpty
            if empty && draft == nil && plannedTrack == nil {
                ContentUnavailableView(
                    "No located photos", systemImage: "location.slash",
                    description: Text(
                        "Try another image filter or add camera position hints for photographs without GPS."))
            } else if layer != .offline {
                NativePhotoMap(
                    cameras: cameras, identity: mapIdentity,
                    satellite: layer == .satellite, selected: $workspace.selectedPhotoID,
                    boxed: boxed, boxSelection: draft == nil ? addToSelection : nil,
                    singleSelection: { id in if draft == nil { selectOne(id) } },
                    pickLocation: draft != nil && workspace.canEdit ? addVertex : nil,
                    gpsPolygons: showPolygons ? polygons.filter { $0.id != draft?.id } : [], gpsDraft: draft,
                    plannedTrack: showTrack ? plannedTrack : nil, showCameras: showCameras, showFrustums: showFrustums)
            } else {
                VStack(spacing: 8) {
                    let renderer = PhotoMapRenderer(
                        identity: mapIdentity, cameras: cameras, selected: workspace.selectedPhotoID,
                        boxed: boxed, plannedTrack: showTrack ? plannedTrack : nil,
                        showCameras: showCameras, showFrustums: showFrustums,
                        areas: showPolygons ? polygons : [], selection: selectOne)
                    CanvasViewport(renderer: renderer, controller: controller) { rect in
                        addToSelection(renderer.cameraIDs(in: rect))
                    }
                }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .overlay(alignment: .bottomTrailing) {
            VStack(spacing: 6) {
                if layer == .offline {
                    Button("Zoom in", systemImage: "plus.magnifyingglass") { controller.zoomIn() }
                    Button("Zoom out", systemImage: "minus.magnifyingglass") { controller.zoomOut() }
                    Button("Fit map", systemImage: "arrow.up.left.and.arrow.down.right") { controller.fit() }
                }
                MapLayersButton {
                    Picker("Base map", selection: $layer) {
                        ForEach(PhotoMapLayer.allCases) { option in
                            Text(option.rawValue).tag(option)
                        }
                    }.pickerStyle(.segmented).disabled(draft != nil)
                    MapCameraLayers(
                        count: cameras.count, cameras: $showCameras, frustums: $showFrustums, distance: $distance)
                    if let plannedTrack {
                        MapLayerToggle(
                            "Planned track", symbol: "point.topleft.down.to.point.bottomright.curvepath",
                            detail: plannedTrack.name, isOn: $showTrack)
                    }
                    if !polygons.isEmpty {
                        MapLayerToggle("Processing boundaries", symbol: "pentagon", color: .green, isOn: $showPolygons)
                    }
                }
            }.labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain).padding(12)
        }
    }

    private func addVertex(_ coordinate: CLLocationCoordinate2D) {
        guard abs(coordinate.latitude) <= 85 else { return }
        let vertex = GpsPolygonVertex(latitude: coordinate.latitude, longitude: coordinate.longitude)
        guard draft?.vertices.contains(vertex) == false else { return }
        draft?.vertices.append(vertex)
    }

    private func selectOne(_ id: String?) {
        boxed.removeAll()
        workspace.selectedPhotoID = id
    }

    private func addToSelection(_ ids: Set<String>) {
        guard showCameras, !ids.isEmpty else { return }
        boxed.formUnion(ids)
        if let id = workspace.selectedPhotoID, cameras.contains(where: { $0.id == id }) {
            boxed.insert(id)
        }
        workspace.selectedPhotoID = nil
    }

    private func selectionActions(_ photos: [Photo]) -> some View {
        HStack {
            Text(photos.count == 1 ? "1 photo selected" : "\(photos.count.formatted()) photos selected")
                .font(.caption)
            Spacer()
            Button("Exclude from processing") { workspace.excludePhotos(photos) }
                .disabled(!workspace.canEdit || !photos.contains(where: \.enabled))
            Button("Delete photos…", role: .destructive) { workspace.deletePhotos(photos) }
                .disabled(!workspace.canEdit)
            Button("Clear selection") { selectOne(nil) }
        }.controlSize(.small)
    }
}
