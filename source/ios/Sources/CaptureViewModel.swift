import EchoDiagnostics
import EchoMobile
import Foundation
import ImageIO
import PhotosUI
import SwiftUI
import UniformTypeIdentifiers

@MainActor
final class CaptureViewModel: ObservableObject {
    let logger: any EchoLogging
    let locationIndex: PhotoLocationIndex
    let scans: ScanLibrary
    let library: CaptureLibrary
    let pairings: any DesktopPairingStore
    let transfer: DesktopTransferClient
    let reviews: DesktopReviewClient
    let reviewLibrary: FileReviewLibrary
    let location: CaptureLocationService
    let engine: NativeAlignmentEngine
    private let videoExtractor: VideoFrameExtractor
    private var videoTask: Task<Void, Never>?
    @Published private(set) var videoProgress: Double?
    let photoSampler: any PhotoSubsetSampling
    let droneImport: DroneImportModel
    let storage: CaptureStorageService
    @Published var projects: [CaptureProject] = []
    @Published var error: String?
    @Published var revision = 0
    @Published var importing = false

    let activity: ForegroundActivity

    init(
        activity: ForegroundActivity, videoExtractor: VideoFrameExtractor, locationIndex: PhotoLocationIndex,
        library: CaptureLibrary, scans: ScanLibrary, transfer: DesktopTransferClient, reviews: DesktopReviewClient,
        reviewLibrary: FileReviewLibrary, engine: NativeAlignmentEngine, location: CaptureLocationService,
        droneImport: DroneImportModel, photoSampler: any PhotoSubsetSampling, storage: CaptureStorageService,
        logger: any EchoLogging, pairings: any DesktopPairingStore
    ) {
        self.activity = activity
        self.videoExtractor = videoExtractor
        self.locationIndex = locationIndex
        self.logger = logger
        self.pairings = pairings
        self.library = library
        self.scans = scans
        self.transfer = transfer
        self.reviews = reviews
        self.reviewLibrary = reviewLibrary
        self.engine = engine
        self.location = location
        self.photoSampler = photoSampler
        self.droneImport = droneImport
        self.storage = storage
        reload()
    }

    func reload() {
        do {
            projects = try library.projects()
            logger.info("capture.library.loaded", fields: ["projects": String(projects.count)])
        } catch {
            logger.failure("capture.library.load", error: error)
            self.error = error.localizedDescription
        }
    }

    func create(name: String) {
        do {
            _ = try library.create(name: name)
            logger.info("capture.project.created")
            reload()
        } catch {
            logger.failure("capture.project.create", error: error)
            self.error = error.localizedDescription
        }
    }

    var canManageProjects: Bool { !engine.working && !importing && !droneImport.busy }

    func rename(_ project: CaptureProject, to name: String) -> Bool {
        guard canManageProjects else {
            error = "Wait for processing or import to finish."
            return false
        }
        do {
            _ = try library.rename(project, to: name)
            logger.info("capture.project.renamed")
            reload()
            revision += 1
            return true
        } catch {
            logger.failure("capture.project.rename", error: error)
            self.error = error.localizedDescription
            return false
        }
    }

    func remove(_ project: CaptureProject) -> Bool {
        guard canManageProjects else {
            error = "Wait for processing or import to finish."
            return false
        }
        do {
            try storage.removeProject(project)
            Task { await locationIndex.remove(project: project.id) }
            logger.info("capture.project.removed")
            engine.forgetSavedRun(project: project.id)
            reload()
            revision += 1
            return true
        } catch {
            logger.failure("capture.project.remove", error: error)
            self.error = error.localizedDescription
            return false
        }
    }

    func clean(_ project: CaptureProject, runID: String?, intermediatesOnly: Bool) throws {
        let operation = EchoLogOperation("capture.storage.clean", logger: logger)
        try operation.perform {
            guard canManageProjects else { throw MobileError("Wait for processing or import to finish.") }
            if intermediatesOnly {
                try storage.removeIntermediates(in: project, runID: runID)
            } else {
                try storage.removeRuns(in: project, runID: runID)
                engine.forgetSavedRun(project: project.id, runID: runID)
            }
            revision += 1
        }
    }

    func renameResult(_ saved: SavedDesktopReview, to name: String) throws {
        let operation = EchoLogOperation("capture.result.rename", logger: logger)
        try operation.perform {
            guard canManageProjects else { throw MobileError("Wait for processing or import to finish.") }
            try reviewLibrary.rename(saved, to: name)
            revision += 1
        }
    }

    func setProjectBanner(_ saved: SavedDesktopReview) throws {
        let operation = EchoLogOperation("capture.banner.set", logger: logger)
        try operation.perform {
            try reviewLibrary.setProjectBanner(saved)
            revision += 1
        }
    }

    func project(for saved: SavedDesktopReview) -> CaptureProject? {
        projects.first { "mobile-" + $0.id.uuidString == saved.review.projectId }
    }

    func removeResult(_ saved: SavedDesktopReview, intermediatesOnly: Bool) throws {
        let operation = EchoLogOperation("capture.result.remove", logger: logger)
        try operation.perform {
            guard canManageProjects else { throw MobileError("Wait for processing or import to finish.") }
            if let project = project(for: saved) {
                try clean(project, runID: saved.id, intermediatesOnly: intermediatesOnly)
            } else {
                if intermediatesOnly {
                    try reviewLibrary.removeIntermediates(saved)
                } else {
                    try reviewLibrary.remove(saved)
                }
                revision += 1
            }
        }
    }

    func savedReviews() async throws -> [SavedDesktopReview] {
        try Task.checkCancellation()
        let reviews = try await Task.detached(priority: .userInitiated) { [reviewLibrary] in
            try reviewLibrary.reviews()
        }.value
        try Task.checkCancellation()
        return reviews
    }

    func photos(_ project: CaptureProject) async throws -> [URL] {
        try Task.checkCancellation()
        let photos = try await Task.detached(priority: .userInitiated) { [library] in
            try library.photos(in: project)
        }.value
        try Task.checkCancellation()
        return photos
    }

    func removePhoto(_ photo: URL, from project: CaptureProject) -> String? {
        removePhotos([photo], from: project)
    }

    func removePhotos(_ photos: Set<URL>, from project: CaptureProject) -> String? {
        guard canManageProjects else { return "Wait for processing or import to finish." }
        do {
            try library.removePhotos(photos, from: project)
            logger.info("capture.photo.removed")
            revision += 1
            return nil
        } catch {
            logger.failure("capture.photo.remove", error: error)
            revision += 1
            return error.localizedDescription
        }
    }

    func cameraSaver(
        for project: CaptureProject, didSave: @escaping @MainActor (URL) -> Void
    ) -> @Sendable (Data) -> String? {
        { [library, logger, self] data in
            do {
                let url = try library.add(data, extension: "jpg", to: project)
                logger.info("capture.photo.saved", fields: ["bytes": String(data.count), "format": "jpg"])
                DispatchQueue.main.async { didSave(url) }
                return nil
            } catch {
                logger.failure("capture.photo.save", error: error)
                let message = error.localizedDescription
                DispatchQueue.main.async { self.error = message }
                return message
            }
        }
    }

    func save(_ data: Data, to project: CaptureProject) async throws {
        try Task.checkCancellation()
        let suffix = try await Task.detached(priority: .userInitiated) { [library] in
            guard let source = CGImageSourceCreateWithData(data as CFData, nil),
                let identifier = CGImageSourceGetType(source),
                let suffix = UTType(identifier as String)?.preferredFilenameExtension
            else { throw MobileError("This file could not be read as a photograph.") }
            _ = try library.add(data, extension: suffix, to: project)
            return suffix
        }.value
        logger.info("capture.photo.saved", fields: ["bytes": String(data.count), "format": suffix])
    }

    func cancelVideo() {
        videoTask?.cancel()
    }

    func importVideo(_ item: PhotosPickerItem, to project: CaptureProject) {
        guard canManageProjects else { return }
        importing = true
        videoProgress = 0
        videoTask = activity.keepAwake { [self] in
            defer {
                importing = false
                videoTask = nil
                videoProgress = nil
                revision += 1
            }
            do {
                guard let movie = try await item.loadTransferable(type: ImportedMovie.self) else {
                    throw MobileError("Cannot load the selected movie.")
                }
                defer { try? FileManager.default.removeItem(at: movie.url) }
                try Task.checkCancellation()
                try await videoExtractor.extract(from: movie.url) { [self] jpeg in
                    try await self.save(jpeg, to: project)
                } progress: { [self] fraction in
                    await MainActor.run { self.videoProgress = fraction }
                }
            } catch {
                if !Task.isCancelled { self.error = error.localizedDescription }
            }
        }
    }

    func importPhotos(_ items: [PhotosPickerItem], to project: CaptureProject) async {
        let trace = EchoLogOperation(
            "capture.photos.import", logger: logger, fields: ["requested": String(items.count)])
        var saved = 0
        importing = true
        defer {
            importing = false
            if saved > 0 { revision += 1 }
        }
        for item in items {
            do {
                guard let data = try await item.loadTransferable(type: Data.self) else {
                    throw MobileError(
                        "A selected photo could not be downloaded. Try again when it is available on this device.")
                }
                try await save(data, to: project)
                saved += 1
            } catch is CancellationError {
                break
            } catch {
                logger.failure("capture.photo.load", error: error)
                self.error = error.localizedDescription
            }
        }
        trace.complete(fields: ["saved": String(saved), "failed": String(items.count - saved)])
    }
}
