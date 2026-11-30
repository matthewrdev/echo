import SwiftUI

@MainActor
final class TextureRestorationEditorModel: ObservableObject {
    @Published var painting = TextureRestorationPainting(alignmentArtifact: "")
    @Published var sourceImageId = ""
    @Published private(set) var visibleCameraIDs: [String] = []
    @Published private(set) var strokeActive = false
    @Published var strength = 1.0
    @Published var radius = 36.0
    @Published var paintingEnabled = true
    @Published var showMask = true
    @Published private(set) var undoHistory: [TextureRestorationPainting] = []
    @Published private(set) var redoHistory: [TextureRestorationPainting] = []
    private(set) var alignment = ""
    private var loaded = false

    var incompatible: Bool { alignment.isEmpty || painting.alignmentArtifact != alignment }
    var savedValue: TextureRestorationPainting? { painting.strokes.isEmpty ? nil : painting }
    var cameraIndex: Int? { visibleCameraIDs.firstIndex(of: sourceImageId) }
    var brush: TextureBrushConfiguration? {
        guard paintingEnabled, !sourceImageId.isEmpty, !incompatible else { return nil }
        return TextureBrushConfiguration(radiusPixels: radius, weight: pow(4, strength))
    }

    func load(_ saved: TextureRestorationPainting?, alignment: String) {
        self.alignment = alignment
        painting = saved ?? TextureRestorationPainting(alignmentArtifact: alignment)
        sourceImageId = painting.strokes.last?.sourceImageId ?? ""
        visibleCameraIDs = []
        strokeActive = false
        undoHistory = []
        redoHistory = []
        loaded = true
    }

    func followRun(_ saved: TextureRestorationPainting?, alignment: String) {
        if !loaded || (painting.strokes.isEmpty && undoHistory.isEmpty && redoHistory.isEmpty) {
            let selectedPhoto = sourceImageId
            load(saved, alignment: alignment)
            if !selectedPhoto.isEmpty { sourceImageId = selectedPhoto }
        } else {
            self.alignment = alignment
        }
    }

    func append(_ stroke: TexturePriorityStroke) {
        let restoration = TextureRestorationStroke(
            sourceImageId: sourceImageId, strength: strength, samples: stroke.samples)
        guard !incompatible, restoration.isValid else { return }
        remember()
        painting.strokes.append(restoration)
    }

    func updateCameras(_ ids: [String]) {
        guard !strokeActive else { return }
        if visibleCameraIDs != ids { visibleCameraIDs = ids }
        if !ids.contains(sourceImageId) { sourceImageId = ids.first ?? "" }
    }

    func moveCamera(by offset: Int) {
        guard !strokeActive, let index = cameraIndex else { return }
        let next = min(max(0, index + offset), visibleCameraIDs.count - 1)
        sourceImageId = visibleCameraIDs[next]
    }

    func beginStroke() { strokeActive = true }
    func endStroke() { strokeActive = false }

    func clear() {
        remember()
        painting = TextureRestorationPainting(alignmentArtifact: alignment)
    }

    func undo() {
        guard let previous = undoHistory.popLast() else { return }
        redoHistory.append(painting)
        painting = previous
    }

    func redo() {
        guard let next = redoHistory.popLast() else { return }
        undoHistory.append(painting)
        painting = next
    }

    private func remember() {
        undoHistory.append(painting)
        redoHistory = []
    }
}
