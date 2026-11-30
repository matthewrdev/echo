import SceneKit
import simd

struct RestorationMaskPreview {
    @MainActor
    func clip(
        _ preview: TexturePriorityPreview, strokes: [TexturePriorityStroke], sources: [String],
        data: CameraInspectionData, artifact: SCNNode
    ) async throws -> TexturePriorityPreview {
        let field = TexturePriorityField(strokes: strokes)
        let visibility = RestorationCameraVisibility()
        var result = preview
        result.positions = []
        result.colours = []
        var influences: [Int: Double] = [:]
        for index in preview.positions.indices {
            if index % 128 == 0 {
                await Task.yield()
                try Task.checkCancellation()
            }
            let point = SIMD3<Double>(preview.positions[index])
            _ = field.logWeight(at: point, influences: &influences)
            let visible = influences.keys.contains { stroke in
                guard sources.indices.contains(stroke) else { return false }
                return visibility.canRestore(
                    SCNVector3(point.x, point.y, point.z), from: sources[stroke], data: data, artifact: artifact)
            }
            if visible {
                result.positions.append(preview.positions[index])
                result.colours.append(preview.colours[index])
            }
        }
        return result
    }
}
