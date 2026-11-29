import CoreWLAN
import EchoDiagnostics
import EchoQuickTransfer
import Foundation

// CoreWLAN scan and association block. Confine the client and all radio access to this serial queue.
final class DesktopDroneWiFiRadio: @unchecked Sendable {
    private let client: CWWiFiClient
    private let queue: DispatchQueue
    private let logger: any EchoLogging
    private var joinedSSID: String?

    init(client: CWWiFiClient, queue: DispatchQueue, logger: any EchoLogging) {
        self.client = client
        self.queue = queue
        self.logger = logger
    }

    func associate(_ credentials: QuickTransferCredentials) async throws {
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            queue.async { [self] in
                do {
                    guard let interface = client.interface(), interface.powerOn() else {
                        throw QuickTransferError("Enable Wi-Fi on your Mac, then retry the drone connection.")
                    }
                    if interface.ssid() != credentials.ssid {
                        logger.info("drone.mac.wifi.scanning")
                        let networks = try interface.scanForNetworks(withSSID: Data(credentials.ssid.utf8))
                        guard
                            let network = networks.filter({ $0.ssid == credentials.ssid })
                                .max(by: { $0.rssiValue < $1.rssiValue })
                        else {
                            throw QuickTransferError(
                                "The drone's Wi-Fi network is not visible. Keep it powered on nearby and retry.")
                        }
                        logger.info("drone.mac.wifi.associating")
                        try interface.associate(to: network, password: credentials.password)
                        joinedSSID = credentials.ssid
                    }
                    continuation.resume()
                } catch {
                    logger.failure("drone.mac.wifi.associate", error: error)
                    continuation.resume(throwing: error)
                }
            }
        }
    }

    func currentSSID() async -> String? {
        await withCheckedContinuation { continuation in
            queue.async { [self] in continuation.resume(returning: client.interface()?.ssid()) }
        }
    }

    func leave(ssid: String) {
        queue.async { [self] in
            // Do not disconnect a network the user joined themselves or switched to during import.
            guard joinedSSID == ssid else { return }
            if let interface = client.interface(), interface.ssid() == ssid { interface.disassociate() }
            joinedSSID = nil
        }
    }
}
