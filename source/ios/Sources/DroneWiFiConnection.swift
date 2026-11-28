import EchoQuickTransfer
import Foundation
import NetworkExtension

@MainActor
final class DroneWiFiConnection: DroneWiFiConnecting {
    private let manager: NEHotspotConfigurationManager
    private var ssid: String?

    init(manager: NEHotspotConfigurationManager) {
        self.manager = manager
    }

    func join(_ credentials: QuickTransferCredentials) async throws {
        defer {
            // apply() has no cancellation API; remove a configuration that completes after dismissal.
            if Task.isCancelled { manager.removeConfiguration(forSSID: credentials.ssid) }
        }
        let configuration = NEHotspotConfiguration(
            ssid: credentials.ssid, passphrase: credentials.password, isWEP: false)
        configuration.joinOnce = true
        ssid = credentials.ssid
        do {
            try await manager.apply(configuration)
        } catch {
            let error = error as NSError
            guard error.domain == NEHotspotConfigurationErrorDomain,
                error.code == NEHotspotConfigurationError.alreadyAssociated.rawValue
            else { throw error }
        }
        try Task.checkCancellation()
    }

    func leave() {
        if let ssid { manager.removeConfiguration(forSSID: ssid) }
        ssid = nil
    }
}
