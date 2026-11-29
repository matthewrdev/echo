import Foundation
import Network

@MainActor
final class LocalDroneHTTPServer {
    private let listener: NWListener
    private let body: Data
    private var connection: NWConnection?
    private var ready = false
    private var failure: Error?

    init(body: Data) throws {
        listener = try NWListener(using: .tcp, on: .any)
        self.body = body
    }

    func start() async throws -> NWEndpoint.Port {
        listener.stateUpdateHandler = { [weak self] state in
            MainActor.assumeIsolated {
                if case .ready = state { self?.ready = true }
                if case .failed(let error) = state { self?.failure = error }
            }
        }
        listener.newConnectionHandler = { [weak self] connection in
            MainActor.assumeIsolated {
                guard let self else { return }
                self.connection = connection
                connection.start(queue: .main)
                connection.receive(minimumIncompleteLength: 1, maximumLength: 4096) { [weak self] _, _, _, _ in
                    MainActor.assumeIsolated {
                        guard let self else { return }
                        let header = Data(
                            "HTTP/1.1 200 OK\r\nContent-Length: \(self.body.count)\r\nConnection: close\r\n\r\n".utf8)
                        connection.send(
                            content: header + self.body, contentContext: .finalMessage, isComplete: true,
                            completion: .idempotent)
                    }
                }
            }
        }
        listener.start(queue: .main)
        let deadline = ContinuousClock.now + .seconds(3)
        while !ready {
            if let failure { throw failure }
            guard ContinuousClock.now < deadline else { throw NSError(domain: "TestListener", code: 1) }
            try await Task.sleep(for: .milliseconds(10))
        }
        guard let port = listener.port else { throw NSError(domain: "TestListener", code: 2) }
        return port
    }

    func stop() {
        connection?.cancel()
        listener.cancel()
    }
}
