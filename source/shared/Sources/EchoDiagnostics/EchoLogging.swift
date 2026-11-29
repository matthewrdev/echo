import Foundation

public protocol EchoLogging: Sendable {
    func record(_ event: String, level: EchoLogLevel, fields: [String: String])
}

extension EchoLogging {
    public func info(_ event: String, fields: [String: String] = [:]) {
        record(event, level: .info, fields: fields)
    }

    public func failure(_ event: String, error: Error, fields: [String: String] = [:]) {
        var fields = fields
        let underlying = error as NSError
        fields["errorDomain"] = underlying.domain
        fields["errorCode"] = String(underlying.code)
        fields["errorType"] = String(reflecting: type(of: error))
        // Descriptions and userInfo can contain credentials, URLs, filenames, or server response bodies.
        let cancelled =
            error is CancellationError
            || (underlying.domain == NSURLErrorDomain && underlying.code == NSURLErrorCancelled)
        record(event + (cancelled ? ".cancelled" : ".failed"), level: cancelled ? .info : .error, fields: fields)
    }
}
