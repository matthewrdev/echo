import EchoDiagnostics
import Foundation

final class ProtocolRecordingLogger: EchoLogging, @unchecked Sendable {
    private let lock = NSLock()
    private var events: [String: [[String: String]]] = [:]

    var records: [String: [[String: String]]] { lock.withLock { events } }

    func record(_ event: String, level: EchoLogLevel, fields: [String: String]) {
        lock.withLock { events[event, default: []].append(fields) }
    }
}
