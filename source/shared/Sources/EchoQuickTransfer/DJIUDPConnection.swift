import EchoDiagnostics
import Foundation
import Network

@MainActor
public final class DJIUDPConnection: QuickTransferDatagrams {
    private let logger: any EchoLogging
    private var waitingError: NWError?
    private var sentPackets = 0
    private var receivedPackets = 0
    private var connection: NWConnection?
    private var packets: [[UInt8]] = []
    private var failure: Error?
    private var ready = false

    public init(logger: any EchoLogging) { self.logger = logger }

    public func open() async throws {
        close()
        let operation = EchoLogOperation("drone.udp.open", logger: logger)
        let parameters = NWParameters.udp
        parameters.requiredInterfaceType = .wifi
        parameters.requiredLocalEndpoint = .hostPort(host: .ipv4(.any), port: 9003)
        let connection = NWConnection(host: "192.168.2.1", port: 9003, using: parameters)
        self.connection = connection
        connection.stateUpdateHandler = { [weak self, weak connection] state in
            MainActor.assumeIsolated {
                guard let self, self.connection === connection else { return }
                self.logger.info("drone.udp.state", fields: ["state": String(describing: state)])
                switch state {
                case .ready:
                    self.ready = true
                    self.waitingError = nil
                case .waiting(let error):
                    self.ready = false
                    self.waitingError = error
                case .failed(let error):
                    self.ready = false
                    self.failure = error
                case .cancelled:
                    self.ready = false
                    self.failure = CancellationError()
                default: break
                }
            }
        }
        connection.pathUpdateHandler = { [weak self, weak connection] path in
            MainActor.assumeIsolated {
                guard let self, self.connection === connection else { return }
                self.logger.info(
                    "drone.udp.path",
                    fields: [
                        "status": String(describing: path.status),
                        "reason": String(describing: path.unsatisfiedReason),
                        "wifi": String(path.usesInterfaceType(.wifi)),
                        "ipv4": String(path.supportsIPv4),
                    ])
            }
        }
        connection.start(queue: .main)
        do {
            let deadline = ContinuousClock.now + .seconds(30)
            while !ready {
                try Task.checkCancellation()
                if let failure { throw failure }
                guard ContinuousClock.now < deadline else {
                    if let waitingError { logger.failure("drone.udp.waiting", error: waitingError) }
                    let reason = connection.currentPath?.unsatisfiedReason
                    logger.info("drone.udp.timeout", fields: ["reason": String(describing: reason)])
                    if reason == .localNetworkDenied {
                        throw QuickTransferError(
                            "Allow Local Network access for Echo in Settings, then retry the drone connection.")
                    }
                    if reason == .wifiDenied {
                        throw QuickTransferError("Enable Wi-Fi in Settings, then reconnect to the drone.")
                    }
                    throw QuickTransferError(
                        "The drone's Wi-Fi connection is not ready. Check that the phone is still joined to the drone's network, then retry."
                    )
                }
                try await Task.sleep(for: .milliseconds(25))
            }
            try Task.checkCancellation()
            receive(connection)
            operation.complete()
        } catch {
            operation.fail(error)
            close()
            throw error
        }
    }

    public func send(_ data: [UInt8]) throws {
        if let failure { throw failure }
        guard let connection, ready else { throw QuickTransferError("The drone connection has closed.") }
        sentPackets += 1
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
        if connection != nil {
            logger.info(
                "drone.udp.closed",
                fields: [
                    "sentPackets": String(sentPackets), "receivedPackets": String(receivedPackets),
                ])
        }
        connection?.cancel()
        connection = nil
        packets = []
        waitingError = nil
        sentPackets = 0
        receivedPackets = 0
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
                    self.receivedPackets += 1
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
