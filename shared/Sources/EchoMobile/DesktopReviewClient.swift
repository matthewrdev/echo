import Foundation

public protocol DesktopReviewClient: Sendable {
    func runs(pairing: DesktopPairing) async throws -> [DesktopRun]
    func review(run: String, pairing: DesktopPairing) async throws -> DesktopReview
    func model(review: DesktopReview, pairing: DesktopPairing, destination: URL) async throws
    func thumbnail(run: String, photo: String, pairing: DesktopPairing) async throws -> Data
}
