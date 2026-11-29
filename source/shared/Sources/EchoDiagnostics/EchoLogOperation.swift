import Foundation

public struct EchoLogOperation: Sendable {
    private let logger: any EchoLogging
    private let name: String
    private let fields: [String: String]
    private let started: ContinuousClock.Instant

    public init(_ name: String, logger: any EchoLogging, fields: [String: String] = [:]) {
        self.logger = logger
        self.name = name
        var fields = fields
        fields["operationId"] = UUID().uuidString
        self.fields = fields
        started = .now
        logger.info(name + ".started", fields: fields)
    }

    public func complete(fields additional: [String: String] = [:]) {
        logger.info(name + ".completed", fields: details(additional))
    }

    public func fail(_ error: Error, fields additional: [String: String] = [:]) {
        logger.failure(name, error: error, fields: details(additional))
    }

    public func perform<T>(_ work: () throws -> T) rethrows -> T {
        do {
            let result = try work()
            complete()
            return result
        } catch {
            fail(error)
            throw error
        }
    }

    public func performAsync<T>(_ work: () async throws -> T) async rethrows -> T {
        do {
            let result = try await work()
            complete()
            return result
        } catch {
            fail(error)
            throw error
        }
    }

    private func details(_ additional: [String: String]) -> [String: String] {
        var result = fields.merging(additional) { _, value in value }
        let duration = started.duration(to: .now).components
        result["elapsedMs"] = String(duration.seconds * 1000 + duration.attoseconds / 1_000_000_000_000_000)
        return result
    }
}
