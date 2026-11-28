import Foundation
import Network

@MainActor
public final class DJIUDPConnection: QuickTransferDatagrams {
    private var connection: NWConnection?
    private var packets: [[UInt8]] = []
    private var failure: Error?
    private var ready = false

    public init() {}

    public func open() async throws {
        close()
        let parameters = NWParameters.udp
        parameters.requiredInterfaceType = .wifi
        parameters.requiredLocalEndpoint = .hostPort(host: .ipv4(.any), port: 9003)
        let connection = NWConnection(host: "192.168.2.1", port: 9003, using: parameters)
        self.connection = connection
        connection.stateUpdateHandler = { [weak self, weak connection] state in
            MainActor.assumeIsolated {
                guard let self, self.connection === connection else { return }
                switch state {
                case .ready: self.ready = true
                case .failed(let error): self.failure = error
                default: break
                }
            }
        }
        connection.start(queue: .main)
        let deadline = ContinuousClock.now + .seconds(12)
        while !ready {
            try Task.checkCancellation()
            if let failure { throw failure }
            guard ContinuousClock.now < deadline else {
                throw QuickTransferError("Could not reach the drone over Wi-Fi.")
            }
            try await Task.sleep(for: .milliseconds(25))
        }
        receive(connection)
    }

    public func send(_ data: [UInt8]) throws {
        if let failure { throw failure }
        guard let connection, ready else { throw QuickTransferError("The drone connection has closed.") }
        connection.send(
            content: Data(data),
            completion: .contentProcessed { [weak self, weak connection] error in
                MainActor.assumeIsolated {
                    guard let self, self.connection === connection else { return }
                    if let error { self.failure = error }
                }
            })
    }

    public func drain() throws -> [[UInt8]] {
        if let failure { throw failure }
        let result = packets
        packets.removeAll(keepingCapacity: true)
        return result
    }

    public func close() {
        connection?.cancel()
        connection = nil
        packets = []
        failure = nil
        ready = false
    }

    private func receive(_ connection: NWConnection) {
        connection.receiveMessage { [weak self, weak connection] data, _, _, error in
            MainActor.assumeIsolated {
                guard let self, let connection, self.connection === connection else { return }
                if let error {
                    self.failure = error
                    return
                }
                if let data {
                    guard self.packets.count < 4096 else {
                        self.failure = QuickTransferError(
                            "The drone sent more data than Echo could process. Reconnect.")
                        return
                    }
                    self.packets.append(Array(data))
                }
                self.receive(connection)
            }
        }
    }
}
