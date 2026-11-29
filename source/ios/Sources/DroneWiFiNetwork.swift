import EchoQuickTransfer
import Foundation
import NetworkExtension

@MainActor
final class DroneWiFiNetwork: QuickTransferWiFiNetwork {
    private let manager: NEHotspotConfigurationManager

    init(manager: NEHotspotConfigurationManager) {
        self.manager = manager
    }

    func apply(_ credentials: QuickTransferCredentials) async throws {
        let configuration = NEHotspotConfiguration(
            ssid: credentials.ssid, passphrase: credentials.password, isWEP: false)
        configuration.joinOnce = true
        do {
            try await manager.apply(configuration)
        } catch {
            let error = error as NSError
            guard error.domain == NEHotspotConfigurationErrorDomain,
                error.code == NEHotspotConfigurationError.alreadyAssociated.rawValue
            else { throw error }
        }
    }

    func currentSSID() async -> String? {
        await NEHotspotNetwork.fetchCurrent()?.ssid
    }

    func remove(ssid: String) {
        manager.removeConfiguration(forSSID: ssid)
    }
}
