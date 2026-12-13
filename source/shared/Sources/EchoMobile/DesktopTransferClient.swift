import Foundation

public protocol DesktopTransferClient: Sendable {
    func project(pairing: DesktopPairing) async throws -> PairedProject
    func upload(
        files: [URL], captureSet: String, pairing: DesktopPairing,
        progress: @escaping @MainActor @Sendable (TransferProgress) -> Void
    ) async throws
    func upload(file: URL, captureSet: String, pairing: DesktopPairing) async throws -> TransferReceipt
}
