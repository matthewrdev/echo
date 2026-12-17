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

extension DesktopTransferClient {
    public func connect(to pairing: DesktopPairing) async throws -> DesktopPairing {
        let primary = try pairing.validatedURL()
        let candidates = pairing.selecting(pairing.address)
        return try await withThrowingTaskGroup(of: DesktopPairing.self) { group in
            for endpoint in [pairing.address] + (candidates.alternateAddresses ?? []) {
                let candidate = candidates.selecting(endpoint)
                guard let url = try? candidate.validatedURL(), url.port == primary.port else { continue }
                group.addTask {
                    if endpoint != pairing.address { try await Task.sleep(for: .milliseconds(300)) }
                    try Task.checkCancellation()
                    let remote = try await project(pairing: candidate)
                    guard remote.id == pairing.projectId else {
                        throw MobileError("The Mac project changed. Scan its current code.")
                    }
                    return candidate
                }
            }
            defer { group.cancelAll() }
            var failure: Error?
            while let result = await group.nextResult() {
                try Task.checkCancellation()
                switch result {
                case .success(let verified): return verified
                case .failure(let error):
                    if failure == nil || error is MobileError { failure = error }
                }
            }
            if let failure = failure as? MobileError { throw failure }
            throw MobileError(
                "Couldn’t reach the Mac. Check Echo’s Local Network access, join the same Wi-Fi or hotspot, then reopen the Mac receiver and scan its new code."
            )
        }
    }
}
