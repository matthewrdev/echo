import CoreLocation
import EchoDiagnostics
import EchoQuickTransfer
import Foundation

@MainActor
final class DesktopDroneWiFiNetwork: NSObject, QuickTransferWiFiNetwork, @preconcurrency CLLocationManagerDelegate {
    private let radio: DesktopDroneWiFiRadio
    private let location: CLLocationManager
    private let logger: any EchoLogging

    init(radio: DesktopDroneWiFiRadio, location: CLLocationManager, logger: any EchoLogging) {
        self.radio = radio
        self.location = location
        self.logger = logger
        super.init()
        location.delegate = self
    }

    func apply(_ credentials: QuickTransferCredentials) async throws {
        guard CLLocationManager.locationServicesEnabled() else {
            throw QuickTransferError(
                "Enable Location Services in System Settings so Echo can find the drone's Wi-Fi network.")
        }
        if location.authorizationStatus == .notDetermined {
            logger.info("drone.mac.wifi.locationPermissionRequested")
            location.requestWhenInUseAuthorization()
        }
        let deadline = ContinuousClock.now + .seconds(45)
        while location.authorizationStatus == .notDetermined {
            try Task.checkCancellation()
            guard ContinuousClock.now < deadline else {
                throw QuickTransferError("Allow Location access for Echo in System Settings, then retry.")
            }
            try await Task.sleep(for: .milliseconds(100))
        }
        guard location.authorizationStatus == .authorizedAlways else {
            throw QuickTransferError(
                "Allow Location access for Echo in System Settings so macOS can reveal the drone's Wi-Fi network.")
        }
        try Task.checkCancellation()
        try await radio.associate(credentials)
    }

    func currentSSID() async -> String? { await radio.currentSSID() }
    func remove(ssid: String) { radio.leave(ssid: ssid) }

    func locationManagerDidChangeAuthorization(_ manager: CLLocationManager) {
        logger.info(
            "drone.mac.wifi.locationAuthorization", fields: ["status": String(manager.authorizationStatus.rawValue)])
    }
}
