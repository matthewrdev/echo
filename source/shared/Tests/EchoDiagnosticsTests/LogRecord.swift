import EchoDiagnostics

struct LogRecord {
    let event: String
    let level: EchoLogLevel
    let fields: [String: String]
}
