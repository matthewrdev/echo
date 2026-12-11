import Foundation

public protocol PhotoSubsetSampling: Sendable {
    func preview(photos: [URL], settings: PhotoSubsetSettings, limit: Int) async throws -> PhotoSubsetPreview
}
