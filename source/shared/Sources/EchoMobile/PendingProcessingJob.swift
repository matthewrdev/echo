import Foundation

public struct PendingProcessingJob: Codable, Sendable {
    public let projectID: UUID
    public let photoNames: [String]
    public let target: String
    public let settings: PhoneProcessingSettings
    public let polygon: ProcessingPolygon?
    public let finalRefinement: Bool

    public init(
        projectID: UUID, photos: [URL], target: String, settings: PhoneProcessingSettings,
        polygon: ProcessingPolygon?, finalRefinement: Bool
    ) {
        self.projectID = projectID
        photoNames = photos.map(\.lastPathComponent)
        self.target = target
        self.settings = settings
        self.polygon = polygon
        self.finalRefinement = finalRefinement
    }

    public func resolve(photos: [URL], projectID: UUID) throws -> [URL] {
        guard self.projectID == projectID, Set(photoNames).count == photoNames.count else {
            throw MobileError("The interrupted job does not match this project.")
        }
        let selected = photoNames.compactMap { name in photos.first { $0.lastPathComponent == name } }
        guard selected.count == photoNames.count else {
            throw MobileError("Some photos from this job were removed. Discard it and select photos for a new run.")
        }
        return selected
    }
}
