import EchoDiagnostics
import Foundation

final class RecordingLogger: EchoLogging, @unchecked Sendable {
    private let lock = NSLock()
    private var events: [LogRecord] = []

    var records: [LogRecord] { lock.withLock { events } }

    func record(_ event: String, level: EchoLogLevel, fields: [String: String]) {
        lock.withLock { events.append(LogRecord(event: event, level: level, fields: fields)) }
    }
}
