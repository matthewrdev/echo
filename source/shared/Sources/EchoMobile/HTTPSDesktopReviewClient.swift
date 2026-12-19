import CryptoKit
import EchoDiagnostics
import Foundation

public struct HTTPSDesktopReviewClient: DesktopReviewClient {
    private let logger: any EchoLogging

    public init(logger: any EchoLogging) { self.logger = logger }

    public func processing(pairing: DesktopPairing, method: String, jobID: String?) async throws
        -> DesktopProcessingStatus
    {
        guard ["GET", "POST", "DELETE"].contains(method) else { throw MobileError("Invalid processing operation.") }
        let bytes = try await data(
            path: ["v1", "processing"], pairing: pairing, limit: 65536, method: method, jobID: jobID)
        let status = try JSONDecoder().decode(DesktopProcessingStatus.self, from: bytes)
        guard status.projectId == pairing.projectId else {
            throw MobileError("The desktop project changed. Pair again.")
        }
        return status
    }

    public func photoThumbnail(photo: String, pairing: DesktopPairing) async throws -> Data {
        try await data(path: ["v1", "photos", photo, "thumbnail"], pairing: pairing, limit: 2 * 1024 * 1024)
    }

    public func photos(pairing: DesktopPairing) async throws -> DesktopPhotoCatalog {
        let bytes = try await data(path: ["v1", "photos"], pairing: pairing, limit: 8 * 1024 * 1024)
        let catalog = try JSONDecoder().decode(DesktopPhotoCatalog.self, from: bytes)
        guard catalog.projectId == pairing.projectId, catalog.photos.count <= 10000,
            Set(catalog.photos.map(\.id)).count == catalog.photos.count
        else { throw MobileError("The desktop photo list changed or is invalid. Pair again.") }
        return catalog
    }

    public func original(photo: DesktopOriginalPhoto, pairing: DesktopPairing) async throws -> Data {
        guard photo.available else { throw MobileError(photo.unavailableReason ?? "This photo cannot be imported.") }
        let bytes = try await data(
            path: ["v1", "photos", photo.id, "original"], pairing: pairing, limit: photo.bytes)
        try photo.verify(bytes)
        try Task.checkCancellation()
        return bytes
    }

    public func runs(pairing: DesktopPairing) async throws -> [DesktopRun] {
        let operation = EchoLogOperation("desktop.runs", logger: logger)
        return try await operation.performAsync {
            return try JSONDecoder().decode(
                [DesktopRun].self, from: await data(path: ["v1", "runs"], pairing: pairing, limit: 1_000_000))
        }
    }

    public func preview(job: String, run: String, pairing: DesktopPairing) async throws -> DesktopReview {
        let bytes = try await data(
            path: ["v1", "processing", "preview"], pairing: pairing, limit: 512 * 1024, jobID: job)
        let preview = try JSONDecoder().decode(DesktopReview.self, from: bytes)
        try preview.validatePreview(project: pairing.projectId, run: run)
        return preview
    }

    public func review(run: String, pairing: DesktopPairing) async throws -> DesktopReview {
        let operation = EchoLogOperation("desktop.review", logger: logger)
        return try await operation.performAsync {
            let bytes = try await data(path: ["v1", "runs", run, "review"], pairing: pairing, limit: 16 * 1024 * 1024)
            let review = try JSONDecoder().decode(DesktopReview.self, from: bytes)
            try review.validate()
            guard review.projectId == pairing.projectId, review.runId == run else {
                throw MobileError("The desktop result changed. Pair again.")
            }
            return review
        }
    }

    public func model(review: DesktopReview, pairing: DesktopPairing, destination: URL) async throws {
        let operation = EchoLogOperation("desktop.model", logger: logger)
        return try await operation.performAsync {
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
    }

    public func thumbnail(run: String, photo: String, pairing: DesktopPairing) async throws -> Data {
        let operation = EchoLogOperation("desktop.thumbnail", logger: logger)
        return try await operation.performAsync {
            return try await data(path: ["v1", "runs", run, "photos", photo], pairing: pairing, limit: 2 * 1024 * 1024)
        }
    }

    private func data(path: [String], pairing: DesktopPairing, limit: Int, method: String = "GET", jobID: String? = nil)
        async throws -> Data
    {
        var url = try pairing.validatedURL()
        for component in path {
            guard !component.isEmpty, component != ".", component != "..",
                !component.contains("/"), !component.contains("\\")
            else {
                throw MobileError("Invalid desktop result identifier.")
            }
            url.appendPathComponent(component)
        }
        if let jobID {
            var components = URLComponents(url: url, resolvingAgainstBaseURL: false)!
            components.queryItems = [URLQueryItem(name: "jobId", value: jobID)]
            url = components.url!
        }
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 60
        configuration.timeoutIntervalForResource = 300
        let pin = PinnedSessionDelegate(pairing: pairing)
        let session = URLSession(configuration: configuration, delegate: pin, delegateQueue: nil)
        defer { session.invalidateAndCancel() }
        var request = URLRequest(url: url)
        request.httpMethod = method
        request.setValue("Bearer " + pairing.token, forHTTPHeaderField: "Authorization")
        let (stream, response) = try await session.bytes(for: request, delegate: pin)
        logger.info("desktop.response", fields: ["status": String((response as? HTTPURLResponse)?.statusCode ?? 0)])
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
