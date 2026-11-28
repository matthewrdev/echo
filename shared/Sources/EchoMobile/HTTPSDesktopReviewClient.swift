import CryptoKit
import Foundation

public struct HTTPSDesktopReviewClient: DesktopReviewClient {
    public init() {}

    public func runs(pairing: DesktopPairing) async throws -> [DesktopRun] {
        try JSONDecoder().decode(
            [DesktopRun].self, from: await data(path: ["v1", "runs"], pairing: pairing, limit: 1_000_000))
    }

    public func review(run: String, pairing: DesktopPairing) async throws -> DesktopReview {
        let bytes = try await data(path: ["v1", "runs", run, "review"], pairing: pairing, limit: 16 * 1024 * 1024)
        let review = try JSONDecoder().decode(DesktopReview.self, from: bytes)
        try review.validate()
        guard review.projectId == pairing.projectId, review.runId == run else {
            throw MobileError("The desktop result changed. Pair again.")
        }
        return review
    }

    public func model(review: DesktopReview, pairing: DesktopPairing, destination: URL) async throws {
        guard review.projectId == pairing.projectId, let expected = review.modelSha256,
            review.modelBytes > 0, review.modelBytes <= 100 * 1024 * 1024
        else {
            throw MobileError("Choose an exported desktop model up to 100 MB.")
        }
        let bytes = try await data(
            path: ["v1", "runs", review.runId, "model"], pairing: pairing, limit: review.modelBytes)
        let hash = SHA256.hash(data: bytes).map { String(format: "%02x", $0) }.joined()
        guard bytes.count == review.modelBytes, hash == expected else {
            throw MobileError("Model verification failed. Download the result again.")
        }
        try Task.checkCancellation()
        try bytes.write(to: destination, options: [.atomic, .completeFileProtectionUnlessOpen])
    }

    public func thumbnail(run: String, photo: String, pairing: DesktopPairing) async throws -> Data {
        try await data(path: ["v1", "runs", run, "photos", photo], pairing: pairing, limit: 2 * 1024 * 1024)
    }

    private func data(path: [String], pairing: DesktopPairing, limit: Int) async throws -> Data {
        var url = try pairing.validatedURL()
        for component in path {
            guard !component.isEmpty, component != ".", component != "..",
                !component.contains("/"), !component.contains("\\")
            else {
                throw MobileError("Invalid desktop result identifier.")
            }
            url.appendPathComponent(component)
        }
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 60
        configuration.timeoutIntervalForResource = 300
        let pin = PinnedSessionDelegate(pairing: pairing)
        let session = URLSession(configuration: configuration, delegate: pin, delegateQueue: nil)
        defer { session.invalidateAndCancel() }
        var request = URLRequest(url: url)
        request.setValue("Bearer " + pairing.token, forHTTPHeaderField: "Authorization")
        let (stream, response) = try await session.bytes(for: request, delegate: pin)
        guard let http = response as? HTTPURLResponse, http.statusCode == 200 else {
            throw MobileError("Desktop result unavailable. Keep the receiver open, finish processing, and reconnect.")
        }
        guard response.expectedContentLength <= limit else {
            throw MobileError("This result exceeds the mobile download limit.")
        }
        var result = Data()
        result.reserveCapacity(min(limit, max(0, Int(response.expectedContentLength))))
        for try await byte in stream {
            guard result.count < limit else { throw MobileError("This result exceeds the mobile download limit.") }
            result.append(byte)
            if result.count.isMultiple(of: 65536) { try Task.checkCancellation() }
        }
        return result
    }
}
