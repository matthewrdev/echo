import EchoDiagnostics
import Foundation

@MainActor
public final class QuickTransferWiFiConnection: QuickTransferWiFiConnecting {
    private let network: any QuickTransferWiFiNetwork
    private let logger: any EchoLogging
    private let timeout: Duration
    private let pollInterval: Duration
    private var ssid: String?
    private var joining = false
    private var generation = UUID()

    public init(
        network: any QuickTransferWiFiNetwork, logger: any EchoLogging,
        timeout: Duration = .seconds(20), pollInterval: Duration = .milliseconds(250)
    ) {
        self.network = network
        self.logger = logger
        self.timeout = timeout
        self.pollInterval = pollInterval
    }

    public func join(_ credentials: QuickTransferCredentials) async throws {
        guard !joining else { throw QuickTransferError("A drone Wi-Fi connection is already in progress.") }
        leave()
        joining = true
        let attempt = generation
        ssid = credentials.ssid
        let operation = EchoLogOperation("drone.wifi.join", logger: logger)
        defer { joining = false }
        do {
            try Task.checkCancellation()
            try await network.apply(credentials)
            try check(attempt)
            logger.info("drone.wifi.configurationApplied")
            let deadline = ContinuousClock.now + timeout
            var lastState: String?
            while true {
                try check(attempt)
                let current = await network.currentSSID()
                try check(attempt)
                let state = current == credentials.ssid ? "matched" : (current == nil ? "unavailable" : "different")
                if state != lastState {
                    logger.info("drone.wifi.association", fields: ["state": state])
                    lastState = state
                }
                if current == credentials.ssid {
                    operation.complete()
                    return
                }
                guard ContinuousClock.now < deadline else {
                    throw QuickTransferError(
                        "Echo could not confirm the drone's Wi-Fi connection. Open Settings > Wi-Fi, join the drone's network, then return and retry."
                    )
                }
                try await Task.sleep(for: pollInterval)
            }
        } catch {
            // apply() can finish after cancellation or dismissal. Remove that late configuration too.
            network.remove(ssid: credentials.ssid)
            ssid = nil
            operation.fail(error)
            throw error
        }
    }

    public func leave() {
        generation = UUID()
        if let ssid {
            network.remove(ssid: ssid)
            logger.info("drone.wifi.left")
        }
        ssid = nil
    }

    private func check(_ attempt: UUID) throws {
        try Task.checkCancellation()
        guard generation == attempt else { throw CancellationError() }
    }
}
