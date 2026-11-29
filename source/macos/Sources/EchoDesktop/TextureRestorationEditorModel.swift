import SwiftUI

@MainActor
final class TextureRestorationEditorModel: ObservableObject {
    @Published var painting = TextureRestorationPainting(alignmentArtifact: "")
    @Published var sourceImageId = ""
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
    var brush: TextureBrushConfiguration? {
        guard paintingEnabled, !sourceImageId.isEmpty, !incompatible else { return nil }
        return TextureBrushConfiguration(radiusPixels: radius, weight: pow(4, strength))
    }

    func load(_ saved: TextureRestorationPainting?, alignment: String) {
        self.alignment = alignment
        painting = saved ?? TextureRestorationPainting(alignmentArtifact: alignment)
        sourceImageId = painting.strokes.last?.sourceImageId ?? ""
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
