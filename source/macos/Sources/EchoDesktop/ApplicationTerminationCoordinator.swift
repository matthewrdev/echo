import AppKit

@MainActor
final class ApplicationTerminationCoordinator {
    private let work: ApplicationWork
    private let confirmation: QuitConfirmation
    private let hostReview: (() -> Bool)?
    private var waitingToQuit = false
    private var approved = false
    private var presenting = false

    init(work: ApplicationWork, confirmation: QuitConfirmation, hostReview: (() -> Bool)? = nil) {
        self.hostReview = hostReview
        self.work = work
        self.confirmation = confirmation
    }

    func requestTermination(reply: @escaping (Bool) -> Void) -> NSApplication.TerminateReply {
        if approved { return .terminateNow }
        if waitingToQuit { return .terminateLater }
        if presenting { return .terminateCancel }
        presenting = true
        defer { presenting = false }
        // A host-only quit has no local cleanup. Answer AppKit in this request.
        if !work.needsTerminationReview {
            approved = hostReview?() ?? true
            return approved ? .terminateNow : .terminateCancel
        }
        guard confirmation.confirmStopAndQuit() else { return .terminateCancel }
        waitingToQuit = true
        Task {
            do {
                try await work.stopForTermination()
                waitingToQuit = false
                approved = true
                reply(true)
            } catch {
                waitingToQuit = false
                confirmation.showFailure(error)
                reply(false)
            }
        }
        return .terminateLater
    }
}
