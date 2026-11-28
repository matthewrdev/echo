import Foundation

public protocol DesktopTransferClient: Sendable {
    func project(pairing: DesktopPairing) async throws -> PairedProject
    func upload(file: URL, captureSet: String, pairing: DesktopPairing) async throws -> TransferReceipt
}
