import EchoMobile
import Foundation

@MainActor
final class PhotoSubsetPreviewModel: ObservableObject {
    private let sampler: any PhotoSubsetSampling
    private var operation: Task<Void, Never>?
    private var generation = UUID()
    @Published private(set) var preview: PhotoSubsetPreview?
    @Published private(set) var busy = false
    @Published private(set) var error: String?

    init(sampler: any PhotoSubsetSampling) {
        self.sampler = sampler
    }

    func generate(photos: [URL], settings: PhotoSubsetSettings, limit: Int) {
        invalidate()
        let generation = self.generation
        busy = true
        operation = Task {
            do {
                let result = try await sampler.preview(photos: photos, settings: settings, limit: limit)
                guard generation == self.generation, !Task.isCancelled else { return }
                preview = result
            } catch is CancellationError {
                // A cancelled or superseded preview never changes the selected photos.
            } catch {
                if generation == self.generation { self.error = error.localizedDescription }
            }
            if generation == self.generation {
                busy = false
                operation = nil
            }
        }
    }

    func invalidate() {
        generation = UUID()
        operation?.cancel()
        operation = nil
        preview = nil
        error = nil
        busy = false
    }
}
