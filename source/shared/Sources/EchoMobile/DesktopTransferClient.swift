import Foundation

public protocol DesktopTransferClient: Sendable {
    func terrain(pairing: DesktopPairing, sourceID: String, area: String) async throws -> CaptureTerrain
    func sharedProject(pairing: DesktopPairing, changes: SharedProjectChanges?) async throws -> SharedProjectSnapshot
    func project(pairing: DesktopPairing) async throws -> PairedProject
    func upload(
        files: [URL], captureSet: String, pairing: DesktopPairing,
        progress: @escaping @MainActor @Sendable (TransferProgress) -> Void
    ) async throws
    func upload(file: URL, captureSet: String, pairing: DesktopPairing) async throws -> TransferReceipt
}
