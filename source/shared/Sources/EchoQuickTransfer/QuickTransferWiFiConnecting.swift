@MainActor
public protocol QuickTransferWiFiConnecting: AnyObject {
    func join(_ credentials: QuickTransferCredentials) async throws
    func leave()
}
