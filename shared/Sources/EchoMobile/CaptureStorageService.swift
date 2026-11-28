import Foundation

public final class CaptureStorageService {
    private let captures: CaptureLibrary
    private let reviews: FileReviewLibrary
    private let files: FileManager

    public init(captures: CaptureLibrary, reviews: FileReviewLibrary, files: FileManager) {
        self.captures = captures
        self.reviews = reviews
        self.files = files
    }

    public func summary(for project: CaptureProject) throws -> CaptureStorageSummary {
        let photos = try captures.photos(in: project)
        let runs = try projectRuns(project).map { run in
            RunStorageUsage(
                run: run, bytes: try bytes(at: run.directory),
                intermediateBytes: try bytes(at: run.directory.appendingPathComponent("stages")))
        }
        return CaptureStorageSummary(
            photoCount: photos.count, photoBytes: try photos.reduce(0) { try $0 + bytes(at: $1) },
            processingCacheBytes: try bytes(at: captures.processingCacheDirectory(for: project)), runs: runs)
    }

    public func removeIntermediates(in project: CaptureProject, runID: String? = nil) throws {
        for run in try selectedRuns(project, runID: runID) { try reviews.removeIntermediates(run) }
        if runID == nil { try removeProcessingCache(in: project) }
    }

    public func removeRuns(in project: CaptureProject, runID: String? = nil) throws {
        for run in try selectedRuns(project, runID: runID) { try reviews.remove(run) }
        if runID == nil { try removeProcessingCache(in: project) }
    }

    public func removeProject(_ project: CaptureProject) throws {
        try removeRuns(in: project)
        try captures.remove(project)
    }

    private func removeProcessingCache(in project: CaptureProject) throws {
        let directory = captures.processingCacheDirectory(for: project)
        if files.fileExists(atPath: directory.path) { try files.removeItem(at: directory) }
    }

    private func projectRuns(_ project: CaptureProject) throws -> [SavedDesktopReview] {
        try reviews.reviews().filter { $0.review.projectId == "mobile-" + project.id.uuidString }
    }

    private func selectedRuns(_ project: CaptureProject, runID: String?) throws -> [SavedDesktopReview] {
        let runs = try projectRuns(project)
        guard let runID else { return runs }
        guard let run = runs.first(where: { $0.id == runID }) else {
            throw MobileError("This run is no longer available in this capture.")
        }
        return [run]
    }

    private func bytes(at url: URL) throws -> Int64 {
        guard files.fileExists(atPath: url.path) else { return 0 }
        let values = try url.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey, .fileSizeKey])
        guard values.isSymbolicLink != true else { return 0 }
        if values.isDirectory == true {
            return try files.contentsOfDirectory(at: url, includingPropertiesForKeys: nil).reduce(0) {
                try $0 + bytes(at: $1)
            }
        }
        return Int64(values.fileSize ?? 0)
    }
}
