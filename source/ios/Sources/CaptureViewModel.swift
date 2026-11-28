import EchoMobile
import Foundation
import ImageIO
import PhotosUI
import SwiftUI
import UniformTypeIdentifiers

@MainActor
final class CaptureViewModel: ObservableObject {
    let library: CaptureLibrary
    let transfer: DesktopTransferClient
    let reviews: DesktopReviewClient
    let reviewLibrary: FileReviewLibrary
    let location: CaptureLocationService
    let engine: NativeAlignmentEngine
    let droneImport: DroneImportModel
    let storage: CaptureStorageService
    @Published var projects: [CaptureProject] = []
    @Published var error: String?
    @Published var revision = 0
    @Published var importing = false

    init(
        library: CaptureLibrary, transfer: DesktopTransferClient, reviews: DesktopReviewClient,
        reviewLibrary: FileReviewLibrary, engine: NativeAlignmentEngine, location: CaptureLocationService,
        droneImport: DroneImportModel, storage: CaptureStorageService
    ) {
        self.library = library
        self.transfer = transfer
        self.reviews = reviews
        self.reviewLibrary = reviewLibrary
        self.engine = engine
        self.location = location
        self.droneImport = droneImport
        self.storage = storage
        reload()
    }

    func reload() {
        do { projects = try library.projects() } catch { self.error = error.localizedDescription }
    }

    func create(name: String) {
        do {
            _ = try library.create(name: name)
            reload()
        } catch { self.error = error.localizedDescription }
    }

    var canManageProjects: Bool { !engine.working && !importing && !droneImport.busy }

    func rename(_ project: CaptureProject, to name: String) -> Bool {
        guard canManageProjects else {
            error = "Wait for processing or import to finish."
            return false
        }
        do {
            _ = try library.rename(project, to: name)
            reload()
            revision += 1
            return true
        } catch {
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
            engine.forgetSavedRun(project: project.id)
            reload()
            revision += 1
            return true
        } catch {
            self.error = error.localizedDescription
            return false
        }
    }

    func clean(_ project: CaptureProject, runID: String?, intermediatesOnly: Bool) throws {
        guard canManageProjects else { throw MobileError("Wait for processing or import to finish.") }
        if intermediatesOnly {
            try storage.removeIntermediates(in: project, runID: runID)
        } else {
            try storage.removeRuns(in: project, runID: runID)
            engine.forgetSavedRun(project: project.id, runID: runID)
        }
        revision += 1
    }

    func renameResult(_ saved: SavedDesktopReview, to name: String) throws {
        guard canManageProjects else { throw MobileError("Wait for processing or import to finish.") }
        try reviewLibrary.rename(saved, to: name)
        revision += 1
    }

    func setProjectBanner(_ saved: SavedDesktopReview) throws {
        try reviewLibrary.setProjectBanner(saved)
        revision += 1
    }

    func project(for saved: SavedDesktopReview) -> CaptureProject? {
        projects.first { "mobile-" + $0.id.uuidString == saved.review.projectId }
    }

    func removeResult(_ saved: SavedDesktopReview, intermediatesOnly: Bool) throws {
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

    func photos(_ project: CaptureProject) -> [URL] {
        do { return try library.photos(in: project) } catch {
            self.error = error.localizedDescription
            return []
        }
    }

    func removePhoto(_ photo: URL, from project: CaptureProject) -> String? {
        guard canManageProjects else { return "Wait for processing or import to finish." }
        do {
            try library.removePhoto(photo, from: project)
            revision += 1
            return nil
        } catch { return error.localizedDescription }
    }

    @discardableResult
    func save(_ data: Data, to project: CaptureProject) -> String? {
        do {
            guard let source = CGImageSourceCreateWithData(data as CFData, nil),
                let identifier = CGImageSourceGetType(source),
                let suffix = UTType(identifier as String)?.preferredFilenameExtension
            else { throw MobileError("This file could not be read as a photograph.") }
            _ = try library.add(data, extension: suffix, to: project)
            revision += 1
            return nil
        } catch {
            self.error = error.localizedDescription
            return error.localizedDescription
        }
    }

    func importPhotos(_ items: [PhotosPickerItem], to project: CaptureProject) async {
        importing = true
        defer { importing = false }
        for item in items {
            do {
                guard let data = try await item.loadTransferable(type: Data.self) else {
                    throw MobileError(
                        "A selected photo could not be downloaded. Try again when it is available on this device.")
                }
                save(data, to: project)
            } catch { self.error = error.localizedDescription }
        }
    }
}
