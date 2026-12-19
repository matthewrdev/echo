import Foundation

@MainActor
protocol ApplicationWork: AnyObject {
    var isWorking: Bool { get }
    var needsTerminationReview: Bool { get }
    func stopForTermination() async throws
}

extension ApplicationWork {
    var needsTerminationReview: Bool { isWorking }
}
