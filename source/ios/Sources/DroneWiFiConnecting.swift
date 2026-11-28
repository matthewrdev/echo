import EchoQuickTransfer

@MainActor
protocol DroneWiFiConnecting: AnyObject {
    func join(_ credentials: QuickTransferCredentials) async throws
    func leave()
}
