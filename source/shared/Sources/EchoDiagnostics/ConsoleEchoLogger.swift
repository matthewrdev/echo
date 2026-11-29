import Foundation
import OSLog

public final class ConsoleEchoLogger: EchoLogging {
    private let logger: Logger
    private let sink: @Sendable (String, EchoLogLevel, String) -> Void

    public init(subsystem: String, sink: @escaping @Sendable (String, EchoLogLevel, String) -> Void = { _, _, _ in }) {
        logger = Logger(subsystem: subsystem, category: "workflows")
        self.sink = sink
    }

    public func record(_ event: String, level: EchoLogLevel, fields: [String: String]) {
        let data = (try? JSONSerialization.data(withJSONObject: fields, options: [.sortedKeys])) ?? Data()
        let details = String(decoding: data, as: UTF8.self)
        switch level {
        case .info: logger.info("\(event, privacy: .public) \(details, privacy: .public)")
        case .warning: logger.warning("\(event, privacy: .public) \(details, privacy: .public)")
        case .error: logger.error("\(event, privacy: .public) \(details, privacy: .public)")
        }
        sink(event, level, details)
    }
}
