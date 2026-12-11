import EchoMobile
import EchoMobileEngine
import Foundation

struct NativePhotoSubsetSampler: PhotoSubsetSampling {
    func preview(photos: [URL], settings: PhotoSubsetSettings, limit: Int) async throws -> PhotoSubsetPreview {
        let task = Task.detached(priority: .userInitiated) {
            try Task.checkCancellation()
            let budget = min(limit, max(3, settings.targetCount))
            var candidates = photos
            var explanation =
                "Spreads the selection across camera positions and viewing directions, with capture-order fallback."
            var similarRemoved = 0
            if settings.method == .likeness {
                guard photos.count <= 500 else {
                    throw MobileError(
                        "Likeness preview supports up to 500 photos on iPhone. Use Coverage or Even spacing for this capture."
                    )
                }
                let request = try JSONEncoder().encode(
                    NativePhotoSubsetRequest(paths: photos.map(\.path), options: settings.likeness))
                var output = Data(count: 1_048_576)
                let capacity = output.count
                let length = request.withUnsafeBytes { input in
                    output.withUnsafeMutableBytes { destination in
                        echo_photo_subset_plan(
                            input.bindMemory(to: UInt8.self).baseAddress, Int32(input.count),
                            destination.bindMemory(to: UInt8.self).baseAddress, Int32(capacity))
                    }
                }
                try Task.checkCancellation()
                guard length > 0, Int(length) <= capacity else {
                    throw MobileError(
                        length == -2
                            ? "Likeness preview reached its time limit. Try Coverage or a smaller capture."
                            : "Could not preview photo likeness. Check that the originals are readable JPEGs under 40 MB."
                    )
                }
                let result = try JSONDecoder().decode(NativePhotoSubsetResult.self, from: output.prefix(Int(length)))
                let kept = Set(result.keptPaths)
                guard kept.isSubset(of: Set(photos.map(\.path))), !kept.isEmpty else {
                    throw MobileError("The likeness preview returned an invalid photo selection.")
                }
                candidates = PhotoSubsetSelector.retainMinimum(photos.filter { kept.contains($0.path) }, from: photos)
                similarRemoved = photos.count - candidates.count
                explanation =
                    result.explanation
                    + " At least three photos are retained when available; coverage sampling then applies your photo budget."
            }
            try Task.checkCancellation()
            let selected: [URL]
            if settings.method == .evenlySpaced {
                selected = PhotoSubsetSelector.evenlySpaced(candidates, count: budget)
                explanation = "Samples evenly through the capture order, retaining the first and last photos."
            } else {
                selected = PhotoBudgetSelector.select(candidates, budget: budget)
            }
            try Task.checkCancellation()
            return PhotoSubsetPreview(
                selected: selected, total: photos.count, similarRemoved: similarRemoved, explanation: explanation)
        }
        return try await withTaskCancellationHandler {
            try await task.value
        } onCancel: {
            task.cancel()
        }
    }
}
