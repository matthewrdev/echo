import UIKit

@MainActor
final class ForegroundActivity {
    private let application: UIApplication
    private var activeCount = 0
    private var previousState = false

    init(application: UIApplication) {
        self.application = application
    }

    func keepAwake(_ operation: @escaping @MainActor () async -> Void) -> Task<Void, Never> {
        if activeCount == 0 {
            previousState = application.isIdleTimerDisabled
            application.isIdleTimerDisabled = true
        }
        activeCount += 1
        return Task {
            defer {
                activeCount -= 1
                if activeCount == 0 {
                    application.isIdleTimerDisabled = previousState
                }
            }
            await operation()
        }
    }
}
