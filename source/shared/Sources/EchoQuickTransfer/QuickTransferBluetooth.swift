import Foundation

@MainActor
public protocol QuickTransferBluetooth: AnyObject {
    func scan() async throws -> [QuickTransferDevice]
    func connect(_ device: QuickTransferDevice, status: (String) -> Void) async throws -> QuickTransferCredentials
    func close()
}
