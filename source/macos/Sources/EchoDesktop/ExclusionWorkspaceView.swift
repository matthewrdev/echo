import EchoRendering
import SceneKit
import SwiftUI

struct ExclusionWorkspaceView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @ObservedObject var textureModel: TexturePriorityEditorModel
    @ObservedObject var restorationModel: TextureRestorationEditorModel
    @State private var restoringPhotos = false
    let presentation: ArtifactPresentation
    let openFeatures: (String) -> Void
    @ObservedObject var controller: SceneViewportController
    @Binding var showGround: Bool
    @Binding var editing: Bool
    @Binding var editingTexture: Bool
    var colourGrade: ColourGrade?
    var histogramBrush: CropBrushConfiguration?
    var histogramSelection: ExclusionRegion?
    var finishHistogramStroke: ((ExclusionRegion) -> Void)?
    var histogramStrokeError: ((String) -> Void)?

    private var alignment: String { workspace.displayedRun?.artifacts["alignment"] ?? "" }
    @State private var regions: [ExclusionRegion] = []
    @State private var selectedID: String?
    @State private var placing = false
    @State private var showObjectMasks = false
    @State private var paintingCrop = false
    @State private var brushRadius = 14.0
    @State private var brushMode: CropRegionMode = .include
    @State private var paintError: String?
    @State private var paintedIDs: [String] = []

    private var bounds: SceneBounds {
        let box = presentation.scene?.rootNode.childNode(withName: "artifact", recursively: false)?.boundingBox
        return SceneBounds(
            positions: box.map { [[$0.min.x, $0.min.y, $0.min.z], [$0.max.x, $0.max.y, $0.max.z]] } ?? [])
    }

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            Artifact3DViewer(
                presentation: presentation, openFeatures: openFeatures,
                controller: controller, showGround: $showGround,
                exclusionRegions: editing ? regions : histogramSelection.map { [$0] } ?? [],
                selectedExclusionID: editing ? selectedID : nil,
                cropBrush: histogramBrush
                    ?? (editing && paintingCrop ? CropBrushConfiguration(radius: brushRadius, mode: brushMode) : nil),
                finishCropStroke: histogramBrush != nil ? finishHistogramStroke : appendPaintedRegion,
                cropStrokeError: histogramBrush != nil ? histogramStrokeError : { paintError = $0 },
                placeExclusion: placing ? place : nil,
                changeExclusion: editing ? change : nil,
                texturePainting: activePainting,
                textureBrush: activeBrush,
                showTexturePriority: editingTexture
                    && (restoringPhotos ? restorationModel.showMask : textureModel.showHeatmap),
                finishTextureStroke: { stroke in
                    if restoringPhotos { restorationModel.append(stroke) } else { textureModel.append(stroke) }
                },
                restoreFromPhoto: { id in
                    restorationModel.followRun(
                        workspace.processingSettings?.textureRestoration, alignment: alignment)
                    restorationModel.sourceImageId = id
                    restoringPhotos = true
                    editingTexture = true
                    editing = false
                }, restorationModel: editingTexture && restoringPhotos ? restorationModel : nil,
                colourGrade: colourGrade)
            if editing {
                Divider()
                editor.frame(width: 280)
            } else if editingTexture {
                Divider()
                ScrollView {
                    VStack(alignment: .leading, spacing: 12) {
                        Picker(selection: $restoringPhotos) {
                            Text("Priority").tag(false)
                            Text("Restore").tag(true)
                        } label: {
                            EmptyView()
                        }
                        .pickerStyle(.segmented).accessibilityLabel("Texture tool")
                        if restoringPhotos {
                            TextureRestorationEditor(
                                workspace: workspace, model: restorationModel, data: presentation.cameraInspection,
                                surfaceAvailable: presentation.scene?.rootNode.childNode(
                                    withName: "artifact", recursively: false
                                )?.geometry?.elements.first?.primitiveType != .point)
                        } else {
                            TexturePriorityEditor(workspace: workspace, model: textureModel)
                        }
                    }
                }.frame(width: 300)
            }
        }
        .onChange(of: workspace.selectedArtifactID) { _, _ in
            loadCropRegions()
            placing = false
            paintingCrop = false
        }
        .onChange(of: editing) { _, active in
            if active { loadCropRegions() }
            placing = false
            paintingCrop = false
        }
        .onChange(of: editingTexture) { _, active in
            if active {
                restorationModel.followRun(
                    workspace.processingSettings?.textureRestoration, alignment: alignment)
                textureModel.followRun(workspace.processingSettings?.texturePriority, alignment: alignment)
            }
            placing = false
            paintingCrop = false
        }
        .onChange(of: alignment) { _, _ in
            editingTexture = false
            restorationModel.followRun(workspace.processingSettings?.textureRestoration, alignment: alignment)
            textureModel.followRun(workspace.processingSettings?.texturePriority, alignment: alignment)
        }
        .onChange(of: workspace.displayedRun?.id) { _, _ in
            editing = false
            editingTexture = false
            restorationModel.followRun(workspace.processingSettings?.textureRestoration, alignment: alignment)
            textureModel.followRun(workspace.processingSettings?.texturePriority, alignment: alignment)
            placing = false
            paintingCrop = false
        }
        .onAppear {
            if editing { loadCropRegions() }
            restorationModel.followRun(workspace.processingSettings?.textureRestoration, alignment: alignment)
            textureModel.followRun(workspace.processingSettings?.texturePriority, alignment: alignment)
        }
    }

    private var activePainting: TexturePriorityPainting? {
        guard editingTexture else { return nil }
        if restoringPhotos { return restorationModel.incompatible ? nil : restorationModel.painting.overlay }
        return textureModel.incompatible ? nil : textureModel.painting
    }

    private var activeBrush: TextureBrushConfiguration? {
        guard editingTexture else { return nil }
        if restoringPhotos { return restorationModel.brush }
        return !textureModel.incompatible ? textureModel.brush : nil
    }

    private func loadCropRegions() {
        regions = workspace.processingSettings?.exclusionRegions ?? []
        selectedID = regions.first?.id
        paintedIDs = []
    }

    private var editor: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                Text("Crop regions").font(.headline)
                Spacer()
                Menu("Add", systemImage: "plus") {
                    ForEach([ExclusionShape.box, .cylinder], id: \.self) { shape in
                        Button(shape.title) {
                            let region = ExclusionRegion(shape: shape, bounds: bounds)
                            regions.append(region)
                            selectedID = region.id
                            paintingCrop = false
                        }
                    }
                }.fixedSize()
            }
            if let run = workspace.displayedRun, !paintingCrop, !placing {
                Button("Mask people and vehicles…", systemImage: "person.crop.rectangle") {
                    showObjectMasks = true
                }
                .sheet(isPresented: $showObjectMasks) {
                    ObjectMaskSheet(workspace: workspace, run: run) { boxes in
                        guard workspace.displayedRun?.id == run.id else { return }
                        regions.append(contentsOf: boxes)
                        selectedID = boxes.first?.id
                    }
                }
                VegetationMaskControl(
                    run: run, root: URL(fileURLWithPath: workspace.root), regions: $regions, selectedID: $selectedID
                )
                .id(run.id)
            }
            Toggle("Paint crop", isOn: $paintingCrop)
                .toggleStyle(.button)
                .onChange(of: paintingCrop) { _, active in
                    if active { placing = false }
                    paintError = nil
                }
            if paintingCrop {
                Picker("Paint mode", selection: $brushMode) {
                    ForEach(CropRegionMode.allCases, id: \.self) { Text($0.title).tag($0) }
                }.pickerStyle(.segmented)
                Text("Brush diameter: \(Int(brushRadius * 2)) px").font(.caption)
                Slider(value: $brushRadius, in: 2...80).accessibilityLabel("Crop brush radius")
                Text(
                    "Hold Option (Alt) and drag to paint a convex outline through the full model depth. Drag to orbit. Escape cancels the stroke."
                )
                .font(.caption).foregroundStyle(.secondary)
            }
            if let paintError { Text(paintError).font(.caption).foregroundStyle(.red) }
            if !paintedIDs.isEmpty {
                Button("Undo last paint") {
                    let id = paintedIDs.removeLast()
                    regions.removeAll { $0.id == id }
                    selectedID = regions.last?.id
                }
            }
            if !regions.isEmpty {
                Picker("Region", selection: $selectedID) {
                    ForEach(Array(regions.enumerated()), id: \.element.id) { index, region in
                        Text(
                            "\(index + 1). \(region.mode.title) \(region.shape.title)\(region.enabled ? "" : " (off)")"
                        )
                        .tag(Optional(region.id))
                    }
                }
            }
            CropPointCountView(scene: presentation.scene, regions: regions).id(presentation.id)
            ScrollView {
                if let index = regions.firstIndex(where: { $0.id == selectedID }) {
                    VStack(alignment: .leading, spacing: 12) {
                        ExclusionRegionEditor(
                            region: binding(for: regions[index]), bounds: bounds, metricScale: presentation.metricScale)
                        if regions[index].shape != .projectedHull {
                            Button(placing ? "Cancel placement" : "Place on surface", systemImage: "scope") {
                                placing.toggle()
                                paintingCrop = false
                            }
                        }
                        if placing {
                            Text("Click a point or triangle to centre this region there.")
                                .font(.caption).foregroundStyle(.secondary)
                        }
                        Button("Remove region", role: .destructive) {
                            paintedIDs.removeAll { $0 == regions[index].id }
                            regions.remove(at: index)
                            selectedID = regions.first?.id
                            placing = false
                        }
                    }
                } else {
                    Text(
                        "Paint an outline, or add a box or cylinder. New regions default to Include. Exclude regions remove points from any included region."
                    )
                    .font(.callout).foregroundStyle(.secondary)
                }
            }
            Text("Save, then process again from Fusion. The point cloud and texture priorities stay reusable.")
                .font(.caption).foregroundStyle(.secondary)
            Button(workspace.busy ? "Saving…" : "Save crop regions") {
                guard var settings = workspace.processingSettings else { return }
                settings.exclusionRegions = regions
                workspace.save(settings: settings)
            }
            .buttonStyle(.borderedProminent)
            .disabled(!workspace.canEdit || !regions.allSatisfy(\.isValid))
            if workspace.processingSettings?.exclusionRegions == regions {
                Label("Saved", systemImage: "checkmark.circle").font(.caption).foregroundStyle(.green)
            }
        }
    }

    private func binding(for region: ExclusionRegion) -> Binding<ExclusionRegion> {
        Binding(
            get: { regions.first { $0.id == region.id } ?? region },
            set: { changed in
                guard let index = regions.firstIndex(where: { $0.id == region.id }) else { return }
                regions[index] = changed
            })
    }

    private func appendPaintedRegion(_ region: ExclusionRegion) {
        regions.append(region)
        selectedID = region.id
        paintedIDs.append(region.id)
        paintError = nil
    }

    private func place(_ point: SCNVector3) {
        guard let index = regions.firstIndex(where: { $0.id == selectedID }) else { return }
        regions[index].place(at: point)
        placing = false
    }

    private func change(_ region: ExclusionRegion) {
        guard let index = regions.firstIndex(where: { $0.id == region.id }) else { return }
        regions[index] = region
    }
}
