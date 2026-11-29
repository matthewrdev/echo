@MainActor
public protocol QuickTransferWiFiNetwork: AnyObject {
    func apply(_ credentials: QuickTransferCredentials) async throws
    func currentSSID() async -> String?
    func remove(ssid: String)
}
