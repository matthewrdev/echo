import CryptoKit
import Foundation

public final class FileReviewLibrary {
    private let root: URL
    private let files: FileManager

    public init(root: URL, files: FileManager) {
        self.root = root
        self.files = files
    }

    public func reviews() throws -> [SavedDesktopReview] {
        try files.createDirectory(at: root, withIntermediateDirectories: true)
        let preferences = try loadPreferences()
        return try files.contentsOfDirectory(at: root, includingPropertiesForKeys: nil)
            .compactMap { directory in
                let path = directory.appendingPathComponent("review.json")
                guard files.fileExists(atPath: path.path) else { return nil }
                let review = try JSONDecoder().decode(DesktopReview.self, from: Data(contentsOf: path))
                try review.validate()
                return SavedDesktopReview(
                    review: review, directory: directory, customName: preferences.names[directory.lastPathComponent],
                    isProjectBanner: preferences.projectBanners[review.projectId] == directory.lastPathComponent)
            }.sorted { $0.savedDate > $1.savedDate }
    }

    public func save(_ review: DesktopReview) throws -> SavedDesktopReview {
        try review.validate()
        let key = SHA256.hash(data: try JSONEncoder().encode([review.projectId, review.runId]))
            .map { String(format: "%02x", $0) }.joined()
        let directory = root.appendingPathComponent(key)
        try files.createDirectory(at: directory, withIntermediateDirectories: true)
        let preferences = try loadPreferences()
        let saved = SavedDesktopReview(
            review: review, directory: directory, customName: preferences.names[key],
            isProjectBanner: preferences.projectBanners[review.projectId] == key)
        let path = directory.appendingPathComponent("review.json")
        if let previous = try? JSONDecoder().decode(DesktopReview.self, from: Data(contentsOf: path)),
            previous.modelSha256 != review.modelSha256, files.fileExists(atPath: saved.modelURL.path)
        {
            try files.removeItem(at: saved.modelURL)
        }
        try JSONEncoder().encode(review).write(to: path, options: [.atomic, .completeFileProtectionUnlessOpen])
        return saved
    }

    public func exportModel(
        _ saved: SavedDesktopReview, includeMetadata: Bool,
        metadataGroups: Set<EchoGlbMetadataGroup> = Set(EchoGlbMetadataGroup.allCases)
    ) throws -> URL {
        try validateSavedReview(saved)
        try saved.review.validate()
        let source = try Data(contentsOf: saved.modelURL, options: .mappedIfSafe)
        let data = try GlbMetadataDocument.replacing(
            in: source, metadata: includeMetadata ? EchoGlbMetadata(review: saved.review) : nil, groups: metadataGroups)
        let directory = files.temporaryDirectory.appendingPathComponent("EchoExports/" + UUID().uuidString)
        try files.createDirectory(at: directory, withIntermediateDirectories: true)
        let output = directory.appendingPathComponent("model.glb")
        do {
            try data.write(to: output, options: .atomic)
            return output
        } catch {
            try? files.removeItem(at: directory)
            throw error
        }
    }

    public func saveEditedModel(
        _ mesh: MobileMesh, source: SavedDesktopReview, textureMimeType: String, coordinatesChanged: Bool = false
    ) throws
        -> SavedDesktopReview
    {
        try validateSavedReview(source)
        var review = source.review
        if coordinatesChanged {
            review = DesktopReview(
                processingSettings: source.review.processingSettings,
                version: source.review.version, projectId: source.review.projectId,
                projectName: source.review.projectName, runId: source.review.runId,
                frame: "local", georeferenced: false, cameras: [], points: [],
                photos: source.review.photos.map {
                    DesktopPhoto(id: $0.id, name: $0.name, hash: $0.hash, placed: false)
                },
                modelBytes: 0)
            review.warnings = [
                "Scale or orientation was edited. Geographic placement, camera poses and quality statistics from the source run no longer apply. Distances are expressed in the chosen local units."
            ]
        }
        review.runId = UUID().uuidString.lowercased()
        review.createdUtc = ISO8601DateFormatter().string(from: Date())
        review.triangleCount = mesh.triangleCount
        review.completedStages = ["export"]
        review.warnings =
            (review.warnings ?? []) + [
                "Edited copy of run " + source.review.runId
                    + ". Crops retain whole triangles and leave open boundaries."
            ]
        let sourceBytes = try Data(contentsOf: source.modelURL, options: .mappedIfSafe)
        let bytes = try MobileMeshEncoder().encode(
            mesh, sourceBytes: sourceBytes, textureMimeType: textureMimeType, clearGeoreference: coordinatesChanged)
        review.modelBytes = bytes.count
        review.modelSha256 = SHA256.hash(data: bytes).map { String(format: "%02x", $0) }.joined()
        let result = try save(review)
        do {
            try bytes.write(to: result.modelURL, options: [.atomic, .completeFileProtectionUnlessOpen])
            for photo in review.photos where files.fileExists(atPath: source.photoURL(photo).path) {
                try files.copyItem(at: source.photoURL(photo), to: result.photoURL(photo))
            }
            try rename(result, to: String(source.title.prefix(70)) + " · edited")
            return result
        } catch {
            try? remove(result)
            throw error
        }
    }

    public func performanceTrace(_ saved: SavedDesktopReview) throws -> ReconstructionTrace? {
        try validateSavedReview(saved)
        guard files.fileExists(atPath: saved.performanceTraceURL.path) else { return nil }
        let trace = try JSONDecoder().decode(
            ReconstructionTrace.self, from: Data(contentsOf: saved.performanceTraceURL, options: .mappedIfSafe))
        try trace.validate(runID: saved.review.runId)
        return trace
    }

    public func removeIntermediates(_ saved: SavedDesktopReview) throws {
        guard
            saved.directory.resolvingSymlinksInPath().deletingLastPathComponent().path
                == root.resolvingSymlinksInPath().path
        else {
            throw MobileError("Invalid saved review.")
        }
        let stages = saved.directory.appendingPathComponent("stages")
        if files.fileExists(atPath: stages.path) { try files.removeItem(at: stages) }
    }

    public func remove(_ saved: SavedDesktopReview) throws {
        guard
            saved.directory.resolvingSymlinksInPath().deletingLastPathComponent().path
                == root.resolvingSymlinksInPath().path
        else {
            throw MobileError("Invalid saved review.")
        }
        try files.removeItem(at: saved.directory)
        var preferences = try loadPreferences()
        preferences.names.removeValue(forKey: saved.id)
        preferences.projectBanners = preferences.projectBanners.filter { $0.value != saved.id }
        try savePreferences(preferences)
    }

    public func rename(_ saved: SavedDesktopReview, to name: String) throws {
        try validateSavedReview(saved)
        let name = name.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty, name.count <= 80,
            !name.unicodeScalars.contains(where: { CharacterSet.controlCharacters.contains($0) })
        else { throw MobileError("Use a name between 1 and 80 characters without line breaks.") }
        var preferences = try loadPreferences()
        preferences.names[saved.id] = name
        try savePreferences(preferences)
    }

    public func setProjectBanner(_ saved: SavedDesktopReview) throws {
        try validateSavedReview(saved)
        var preferences = try loadPreferences()
        preferences.projectBanners[saved.review.projectId] = saved.id
        try savePreferences(preferences)
    }

    private func validateSavedReview(_ saved: SavedDesktopReview) throws {
        guard
            saved.directory.resolvingSymlinksInPath().deletingLastPathComponent().path
                == root.resolvingSymlinksInPath().path,
            files.fileExists(atPath: saved.directory.appendingPathComponent("review.json").path)
        else { throw MobileError("Invalid saved review.") }
    }

    private func loadPreferences() throws -> ReviewLibraryPreferences {
        let path = root.appendingPathComponent("presentation.json")
        guard files.fileExists(atPath: path.path) else { return ReviewLibraryPreferences() }
        return try JSONDecoder().decode(ReviewLibraryPreferences.self, from: Data(contentsOf: path))
    }

    private func savePreferences(_ preferences: ReviewLibraryPreferences) throws {
        try JSONEncoder().encode(preferences).write(
            to: root.appendingPathComponent("presentation.json"), options: [.atomic, .completeFileProtectionUnlessOpen])
    }
}
