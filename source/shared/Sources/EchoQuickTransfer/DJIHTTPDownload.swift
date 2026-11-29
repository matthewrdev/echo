import Foundation
import Network

@MainActor
final class DJIHTTPDownload {
    private let connection: NWConnection
    private var response: DJIHTTPResponse
    private var ready = false
    private var ended = false
    private var failure: Error?

    init(limit: Int, range: Bool) {
        let parameters = NWParameters.tcp
        parameters.requiredInterfaceType = .wifi
        connection = NWConnection(host: "192.168.2.1", port: 80, using: parameters)
        response = DJIHTTPResponse(limit: limit, range: range)
    }

    init(connection: NWConnection, limit: Int, range: Bool) {
        self.connection = connection
        response = DJIHTTPResponse(limit: limit, range: range)
    }

    func fetch(path: String, prefix: Int?) async throws -> Data {
        // The callbacks hold weak references. Keep a temporary download alive across every suspension.
        defer { withExtendedLifetime(self) { connection.cancel() } }
        connection.stateUpdateHandler = { [weak self] state in
            MainActor.assumeIsolated {
                switch state {
                case .ready: self?.ready = true
                case .failed(let error): self?.failure = error
                default: break
                }
            }
        }
        connection.start(queue: .main)
        let deadline = ContinuousClock.now + .seconds(prefix == nil ? 120 : 10)
        while !ready { try await pause(until: deadline) }
        let range = prefix.map { "Range: bytes=0-\($0 - 1)\r\n" } ?? ""
        let request = "GET \(path) HTTP/1.1\r\nHost: 192.168.2.1\r\nConnection: close\r\n\(range)\r\n"
        connection.send(
            content: Data(request.utf8),
            completion: .contentProcessed { [weak self] error in
                MainActor.assumeIsolated {
                    if let error { self?.failure = error }
                }
            })
        receive()
        while !response.complete {
            if ended { throw QuickTransferError("The photo download ended early. Retry the import.") }
            try await pause(until: deadline)
        }
        try Task.checkCancellation()
        return response.body
    }

    private func receive() {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 65_536) { [weak self] data, _, ended, error in
            MainActor.assumeIsolated {
                guard let self else { return }
                if let error {
                    self.failure = error
                    return
                }
                do {
                    if let data { try self.response.append(data) }
                    self.ended = ended
                    if !ended && !self.response.complete { self.receive() }
                } catch { self.failure = error }
            }
        }
    }

    private func pause(until deadline: ContinuousClock.Instant) async throws {
        try Task.checkCancellation()
        if let failure { throw failure }
        guard ContinuousClock.now < deadline else {
            throw QuickTransferError("The photo download timed out. Move closer and retry.")
        }
        try await Task.sleep(for: .milliseconds(25))
    }
}
