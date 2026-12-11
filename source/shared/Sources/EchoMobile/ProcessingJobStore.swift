import Foundation

public protocol ProcessingJobStore {
    func load(_ project: CaptureProject) throws -> PendingProcessingJob?
    func save(_ job: PendingProcessingJob, project: CaptureProject) throws
    func remove(_ project: CaptureProject) throws
}
