import Foundation

public protocol CaptureLibrary {
    func capturePath(in project: CaptureProject) throws -> CapturePath
    func saveCapturePath(_ path: CapturePath, in project: CaptureProject) throws
    func fieldNotes(in project: CaptureProject) throws -> [FieldNote]
    func saveFieldNotes(_ notes: [FieldNote], in project: CaptureProject) throws
    func outputs(in project: CaptureProject) throws -> CaptureOutputs
    func saveOutputs(_ outputs: CaptureOutputs, in project: CaptureProject) throws
    func projects() throws -> [CaptureProject]
    func create(name: String) throws -> CaptureProject
    func rename(_ project: CaptureProject, to name: String) throws -> CaptureProject
    func remove(_ project: CaptureProject) throws
    func removePhotos(_ photos: Set<URL>, from project: CaptureProject) throws
    func photoGroups(in project: CaptureProject) throws -> CapturePhotoGroups
    func savePhotoGroups(_ groups: CapturePhotoGroups, in project: CaptureProject) throws
    func photos(in project: CaptureProject) throws -> [URL]
    func add(_ data: Data, extension suffix: String, to project: CaptureProject) throws -> URL
    func imagesDirectory(for project: CaptureProject) -> URL
    func previewURL(for project: CaptureProject) -> URL
    func processingConfiguration(in project: CaptureProject) throws -> CaptureProcessingConfiguration
    func saveProcessingConfiguration(_ configuration: CaptureProcessingConfiguration, in project: CaptureProject) throws
    func previewSelection(in project: CaptureProject) throws -> [URL]
    func savePreviewSelection(_ photos: [URL], in project: CaptureProject) throws
}

extension CaptureLibrary {
    public func removePhoto(_ photo: URL, from project: CaptureProject) throws {
        try removePhotos([photo], from: project)
    }

    @discardableResult
    public func saveProcessingSettings(_ settings: PhoneProcessingSettings, in project: CaptureProject) throws
        -> CaptureProcessingConfiguration
    {
        var configuration = try processingConfiguration(in: project)
        let settings = settings.boundedForMobileRun()
        if configuration.settings.photoLimit != settings.photoLimit, try outputs(in: project).active == nil {
            let photos = try photos(in: project)
            try savePreviewSelection(PhotoBudgetSelector.select(photos, budget: settings.photoLimit), in: project)
        }
        configuration.settings = settings
        try saveProcessingConfiguration(configuration, in: project)
        return configuration
    }

    public func processingCacheDirectory(for project: CaptureProject) -> URL {
        imagesDirectory(for: project).deletingLastPathComponent().appendingPathComponent("ProcessingCache")
    }
}
