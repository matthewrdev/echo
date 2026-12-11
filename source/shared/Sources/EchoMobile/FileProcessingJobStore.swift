import Foundation

public final class FileProcessingJobStore: ProcessingJobStore {
    private let captures: CaptureLibrary
    private let files: FileManager

    public init(captures: CaptureLibrary, files: FileManager) {
        self.captures = captures
        self.files = files
    }

    public func load(_ project: CaptureProject) throws -> PendingProcessingJob? {
        let path = path(project)
        guard files.fileExists(atPath: path.path) else { return nil }
        return try JSONDecoder().decode(PendingProcessingJob.self, from: Data(contentsOf: path))
    }

    public func save(_ job: PendingProcessingJob, project: CaptureProject) throws {
        guard job.projectID == project.id else { throw MobileError("The job belongs to another project.") }
        try JSONEncoder().encode(job).write(to: path(project), options: [.atomic, .completeFileProtectionUnlessOpen])
    }

    public func remove(_ project: CaptureProject) throws {
        let path = path(project)
        if files.fileExists(atPath: path.path) { try files.removeItem(at: path) }
    }

    private func path(_ project: CaptureProject) -> URL {
        captures.imagesDirectory(for: project).deletingLastPathComponent().appendingPathComponent("pending-job.json")
    }
}
