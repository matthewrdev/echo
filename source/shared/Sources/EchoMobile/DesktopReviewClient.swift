import Foundation

public protocol DesktopReviewClient: Sendable {
    func preview(job: String, run: String, pairing: DesktopPairing) async throws -> DesktopReview
    func processing(pairing: DesktopPairing, method: String, jobID: String?) async throws -> DesktopProcessingStatus
    func photoThumbnail(photo: String, pairing: DesktopPairing) async throws -> Data
    func photos(pairing: DesktopPairing) async throws -> DesktopPhotoCatalog
    func original(photo: DesktopOriginalPhoto, pairing: DesktopPairing) async throws -> Data
    func runs(pairing: DesktopPairing) async throws -> [DesktopRun]
    func review(run: String, pairing: DesktopPairing) async throws -> DesktopReview
    func model(review: DesktopReview, pairing: DesktopPairing, destination: URL) async throws
    func thumbnail(run: String, photo: String, pairing: DesktopPairing) async throws -> Data
}

extension DesktopReviewClient {
    public func preview(job: String, run: String, pairing: DesktopPairing) async throws -> DesktopReview {
        throw MobileError("This connection does not support live previews.")
    }

    public func photoThumbnail(photo: String, pairing: DesktopPairing) async throws -> Data {
        throw MobileError("Photo thumbnail unavailable.")
    }

    public func photos(pairing: DesktopPairing) async throws -> DesktopPhotoCatalog {
        throw MobileError("Photo import is unavailable. Update Echo on your Mac.")
    }

    public func original(photo: DesktopOriginalPhoto, pairing: DesktopPairing) async throws -> Data {
        throw MobileError("Photo import is unavailable. Update Echo on your Mac.")
    }

    public func processing(pairing: DesktopPairing, method: String, jobID: String?) async throws
        -> DesktopProcessingStatus
    {
        throw MobileError("Processing control is unavailable for this connection.")
    }
}
