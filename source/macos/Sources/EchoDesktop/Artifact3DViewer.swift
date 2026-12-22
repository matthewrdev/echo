import EchoDensity
import EchoMobile
import EchoRendering
import SceneKit
import SwiftUI

struct Artifact3DViewer: View {
    let presentation: ArtifactPresentation
    let openFeatures: (String) -> Void
    @ObservedObject var controller: SceneViewportController
    @Binding var showGround: Bool
    var exclusionRegions: [ExclusionRegion] = []
    var selectedExclusionID: String?
    var selectSurfacePoint: ((SCNVector3) -> Void)?
    var cropBrush: CropBrushConfiguration?
    var finishCropStroke: ((ExclusionRegion) -> Void)?
    var cropStrokeError: ((String) -> Void)?
    var placeExclusion: ((SCNVector3) -> Void)?
    var changeExclusion: ((ExclusionRegion) -> Void)?
    var texturePainting: TexturePriorityPainting?
    var textureBrush: TextureBrushConfiguration?
    var showTexturePriority = false
    var finishTextureStroke: ((TexturePriorityStroke) -> Void)?
    var restoreFromPhoto: ((String) -> Void)?
    var restorationModel: TextureRestorationEditorModel?
    var colourGrade: ColourGrade?
    @AppStorage("viewerShowBackFaces") private var showBackFaces = true
    @StateObject private var measurement = SurfaceDistance()
    @State private var showTileSettings = false
    @State private var showSourceCamera = false
    @State private var selected: SparseSelection?
    @State private var observationIndex = 0.0

    @State private var analysis = false
    @State private var analysisPoint: SCNVector3?

    private var surfaceNode: SCNNode? {
        guard selectSurfacePoint == nil, placeExclusion == nil, cropBrush == nil, textureBrush == nil,
            restorationModel == nil, texturePainting == nil, presentation.lod == nil,
            let node = presentation.scene?.rootNode.childNode(withName: "artifact", recursively: false),
            node.geometry?.elements.first?.primitiveType == .triangles
        else { return nil }
        return node
    }

    private var pointSelection: ((SCNVector3) -> Void)? {
        if analysis, surfaceNode != nil { return { analysisPoint = $0 } }
        return selectSurfacePoint
    }

    private var mode: MeshViewMode { presentation.meshMode }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(alignment: .top, spacing: 12) {
                SceneViewport(
                    presentation: presentation, controller: controller, measurement: measurement,
                    inspectDensity: presentation.density != nil && mode.usesAtlas, showGround: showGround,
                    showBackFaces: showBackFaces,
                    selected: selected,
                    selection: {
                        selected = $0
                        observationIndex = 0
                    }, exclusionRegions: exclusionRegions, selectedExclusionID: selectedExclusionID,
                    selectSurfacePoint: pointSelection, cropBrush: cropBrush, finishCropStroke: finishCropStroke,
                    cropStrokeError: cropStrokeError, placeExclusion: placeExclusion,
                    changeExclusion: changeExclusion,
                    texturePainting: texturePainting, textureBrush: textureBrush,
                    showTexturePriority: showTexturePriority, finishTextureStroke: finishTextureStroke,
                    restorationModel: restorationModel,
                    colourGrade: colourGrade
                )
                .onChange(of: presentation.id) {
                    analysis = false
                    analysisPoint = nil
                    controller.densityHover.clear()
                    measurement.clear()
                }
                .onDisappear { measurement.clear() }
                .overlay(alignment: .bottom) {
                    SurfaceDistanceBadge(measurement, metric: presentation.metricScale)
                }
                .onChange(of: mode) { controller.densityHover.clear() }
                .overlay(alignment: .topLeading) {
                    if mode == .holes, let holes = presentation.holes {
                        SurfaceHoleOverlay(holes: holes, metric: presentation.metricScale, controller: controller)
                            .id(presentation.id)
                    } else if mode == .inclination {
                        Text(
                            "Blue <85° · Yellow 85–95° · Orange >95° to <150° · Purple ≥150°\nRelative to +Y using face winding"
                        )
                        .font(.caption).padding(8).background(.regularMaterial).padding(10)
                    } else if let density = presentation.density, mode.usesAtlas {
                        TexelDensityOverlay(
                            density: density, metric: presentation.metricScale, heatmap: mode == .density,
                            hover: controller.densityHover, scene: presentation.scene
                        )
                        .id(presentation.id)
                    } else if mode == .density {
                        Text("Texel density unavailable").padding(8).background(.regularMaterial).padding(10)
                    }
                }
                .overlay(alignment: .bottomTrailing) {
                    VStack(alignment: .trailing, spacing: 10) {
                        SceneOrientationView(orientation: controller.orientation, metricScale: presentation.metricScale)
                        SceneOrientationControls(controller: controller, metricScale: presentation.metricScale)
                        if surfaceNode != nil {
                            Button("Surface analysis", systemImage: "square.3.layers.3d") {
                                analysisPoint = nil
                                analysis.toggle()
                            }.labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain).help(
                                "Sections, contours, orthographic export and photo inspection")
                        }
                        if let lod = presentation.lod {
                            Button("Tile settings", systemImage: "square.stack.3d.up") { showTileSettings = true }
                                .labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain)
                                .popover(isPresented: $showTileSettings) { TileControls(lod: lod) }
                        }
                        if let data = presentation.cameraInspection, let scene = presentation.scene,
                            case .camera(let imageID) = selected
                        {
                            Button("Source camera", systemImage: "camera") { showSourceCamera = true }
                                .labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain)
                                .popover(isPresented: $showSourceCamera) {
                                    SourceCameraComparison(
                                        data: data, imageID: imageID, scene: scene, move: controller.moveCamera,
                                        cameraKey: controller.handleCameraKey, clear: { selected = nil },
                                        restore: restoreFromPhoto.map { action in
                                            {
                                                action(imageID)
                                                selected = nil
                                            }
                                        }
                                    )
                                    .frame(width: 520).padding(10)
                                }
                        }

                        SceneViewControls(
                            controller: controller, showGround: $showGround, showBackFaces: $showBackFaces,
                            metricScale: presentation.metricScale
                        )
                        .padding(presentation.fusion == nil ? 0 : 6)
                        .background {
                            if presentation.fusion != nil {
                                RoundedRectangle(cornerRadius: 6).fill(.regularMaterial)
                            }
                        }
                        Text(presentation.detail).font(.caption).foregroundStyle(.secondary)
                            .multilineTextAlignment(.trailing).fixedSize(horizontal: false, vertical: true)
                            .padding(6).background(.regularMaterial, in: RoundedRectangle(cornerRadius: 6))
                    }.padding(10)
                }
                if analysis, let node = surfaceNode {
                    SurfaceAnalysisPanel(
                        artifact: node, camera: controller.view?.pointOfView, metric: presentation.metricScale,
                        origin: presentation.origin, data: presentation.cameraInspection, point: analysisPoint,
                        inspect: { id in
                            selected = .camera(id)
                            showSourceCamera = true
                        }, close: { analysis = false }
                    )
                    .id(presentation.id)
                }
                if let data = presentation.sparseInspection, let selected {
                    Divider()
                    VStack(alignment: .leading, spacing: 10) {
                        HStack {
                            Spacer()
                            Button("Clear selection", systemImage: "xmark") { self.selected = nil }
                                .labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain).help("Clear selection")
                        }
                        if case .point(let selectedTrack) = selected, data.tracks.indices.contains(selectedTrack) {
                            let track = data.tracks[selectedTrack]
                            Text("Point \(selectedTrack + 1) · \(track.observations.count) source photos").font(
                                .headline)
                            Text(
                                track.position.map { $0.formatted(.number.precision(.fractionLength(3))) }.joined(
                                    separator: ", ")
                            )
                            .font(.caption).textSelection(.enabled)
                            HStack {
                                Button("Previous photo", systemImage: "chevron.left") {
                                    observationIndex = max(0, observationIndex - 1)
                                }
                                .disabled(observationIndex == 0)
                                Text("Photo \(Int(observationIndex) + 1) of \(track.observations.count)").font(.caption)
                                Button("Next photo", systemImage: "chevron.right") {
                                    observationIndex = min(Double(track.observations.count - 1), observationIndex + 1)
                                }
                                .disabled(Int(observationIndex) >= track.observations.count - 1)
                            }.labelStyle(ViewerIconLabelStyle()).buttonStyle(.plain)
                            if track.observations.count > 1 {
                                Slider(value: $observationIndex, in: 0...Double(track.observations.count - 1), step: 1)
                                    .accessibilityLabel("Source photograph")
                            }
                            SparseObservationView(
                                data: data,
                                observation: track.observations[
                                    min(Int(observationIndex), track.observations.count - 1)],
                                openFeatures: openFeatures)
                        } else if case .camera(let imageID) = selected {
                            SparseCameraInspector(data: data, imageID: imageID, openFeatures: openFeatures)
                        }
                    }.frame(width: 340).frame(maxHeight: .infinity, alignment: .top)
                }
            }
        }
        .onChange(of: texturePainting != nil) { _, active in
            if active { selected = nil }
        }
        .onChange(of: presentation.id) { _, _ in
            if case .camera(let imageID) = selected {
                let cameraStillPresent =
                    presentation.cameraInspection?.cameras[imageID] != nil
                    || presentation.sparseInspection?.cameras[imageID] != nil
                if cameraStillPresent { return }
            }
            selected = nil
            observationIndex = 0
        }
        .onChange(of: presentation.sceneIdentity) { _, _ in
            selected = nil
            observationIndex = 0
        }
    }
}
