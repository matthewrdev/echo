import Foundation

final class FileProcessingQueueStore: ProcessingQueueStore {
    private let root: URL
    private let files: FileManager

    init(root: URL, files: FileManager) {
        self.root = root
        self.files = files
    }

    func load() throws -> [QueuedProcessingJob] {
        let url = root.appendingPathComponent("queue.json")
        guard files.fileExists(atPath: url.path) else { return [] }
        return try JSONDecoder().decode([QueuedProcessingJob].self, from: Data(contentsOf: url))
    }

    func save(_ jobs: [QueuedProcessingJob]) throws {
        try files.createDirectory(at: root, withIntermediateDirectories: true)
        try JSONEncoder().encode(jobs).write(to: root.appendingPathComponent("queue.json"), options: .atomic)
    }

    func settingsURL(for job: QueuedProcessingJob) throws -> URL {
        try files.createDirectory(at: root, withIntermediateDirectories: true)
        let url = root.appendingPathComponent(job.id.uuidString + "-settings.json")
        try JSONEncoder().encode(job.settings).write(to: url, options: .atomic)
        return url
    }
}
