import Foundation

protocol ProcessingQueueStore {
    func load() throws -> [QueuedProcessingJob]
    func save(_ jobs: [QueuedProcessingJob]) throws
    func settingsURL(for job: QueuedProcessingJob) throws -> URL
}
