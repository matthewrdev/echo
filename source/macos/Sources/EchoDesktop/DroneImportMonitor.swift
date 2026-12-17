import Foundation
import os

// Keep only the latest update so fast imports cannot queue thousands of UI tasks.
final class DroneImportMonitor: Sendable {
    private let latest = OSAllocatedUnfairLock(initialState: DroneImportProgress(stage: "Preparing…"))

    var snapshot: DroneImportProgress { latest.withLock { $0 } }

    func update(_ stage: String, detail: String = "", fraction: Double? = nil) {
        latest.withLock { $0 = DroneImportProgress(stage: stage, detail: detail, fraction: fraction) }
    }

    func receive(_ line: String, stage: String) {
        guard line.first == "{",
            let event = try? JSONDecoder().decode(PhotoImportProgress.self, from: Data(line.utf8)),
            event.isImportEvent
        else { return }
        update(stage, detail: event.detail, fraction: event.fractionCompleted)
    }
}
