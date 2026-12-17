import CryptoKit
import EchoDiagnostics
import Foundation

public struct HTTPSDesktopTransferClient: DesktopTransferClient {
    private let logger: any EchoLogging

    public init(logger: any EchoLogging) { self.logger = logger }

    public func terrain(pairing: DesktopPairing, sourceID: String, area: String) async throws -> CaptureTerrain {
        let session = makeSession(pairing)
        defer { session.invalidateAndCancel() }
        let url = try pairing.validatedURL().appendingPathComponent("v1/dem").appending(queryItems: [
            URLQueryItem(name: "sourceId", value: sourceID), URLQueryItem(name: "area", value: area),
        ])
        var request = URLRequest(url: url)
        request.setValue("Bearer " + pairing.token, forHTTPHeaderField: "Authorization")
        let (data, response) = try await session.data(for: request)
        try validate(response, data: data)
        let terrain = try JSONDecoder().decode(CaptureTerrain.self, from: data)
        guard terrain.projectId == pairing.projectId, terrain.sourceId == sourceID else {
            throw MobileError("The selected project or elevation source changed. Sync again.")
        }
        try terrain.validate()
        return terrain
    }

    public func sharedProject(pairing: DesktopPairing, changes: SharedProjectChanges?) async throws
        -> SharedProjectSnapshot
    {
        let session = makeSession(pairing)
        defer { session.invalidateAndCancel() }
        var request = URLRequest(url: try pairing.validatedURL().appendingPathComponent("v1/outputs"))
        request.setValue("Bearer " + pairing.token, forHTTPHeaderField: "Authorization")
        if let changes {
            request.httpMethod = "PUT"
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
            request.httpBody = try JSONEncoder().encode(changes)
        }
        let (data, response) = try await session.data(for: request)
        try validate(response, data: data)
        let result = try JSONDecoder().decode(SharedProjectSnapshot.self, from: data)
        guard result.projectId == pairing.projectId else {
            throw MobileError("The desktop project changed. Pair again.")
        }
        return result
    }

    public func project(pairing: DesktopPairing) async throws -> PairedProject {
        let operation = EchoLogOperation("desktop.project", logger: logger)
        return try await operation.performAsync {
            let url = try pairing.validatedURL().appendingPathComponent("v1/project")
            let session = makeSession(pairing, connecting: true)
            defer { session.invalidateAndCancel() }
            var request = URLRequest(url: url)
            request.setValue("Bearer " + pairing.token, forHTTPHeaderField: "Authorization")
            let (data, response) = try await session.data(for: request)
            try validate(response, data: data)
            let project = try JSONDecoder().decode(PairedProject.self, from: data)
            guard project.id == pairing.projectId else { throw MobileError("The desktop project changed. Pair again.") }
            return project
        }
    }

    public func upload(file: URL, captureSet: String, pairing: DesktopPairing) async throws -> TransferReceipt {
        let session = makeSession(pairing)
        defer { session.invalidateAndCancel() }
        let hash = try checksum(file)
        return try await upload(file: file, captureSet: captureSet, pairing: pairing, session: session, hash: hash)
    }

    public func upload(
        files: [URL], captureSet: String, pairing: DesktopPairing,
        progress: @escaping @MainActor @Sendable (TransferProgress) -> Void
    ) async throws {
        guard !files.isEmpty else { return }
        let session = makeSession(pairing)
        defer { session.invalidateAndCancel() }
        let received = try await receivedPhotos(session: session, pairing: pairing, captureSet: captureSet)
        // Older receivers reject concurrent requests and have no received-photo endpoint.
        let parallelism = received == nil ? 1 : 4
        try await withThrowingTaskGroup(of: Bool.self) { group in
            var confirmed = 0
            var skipped = 0
            var next = 0
            while confirmed < files.count {
                try Task.checkCancellation()
                while next < files.count && next - confirmed < parallelism {
                    let file = files[next]
                    next += 1
                    group.addTask {
                        let hash = try checksum(file)
                        if received?.contains(hash) == true { return true }
                        _ = try await upload(
                            file: file, captureSet: captureSet, pairing: pairing, session: session, hash: hash)
                        return false
                    }
                }
                guard let alreadySaved = try await group.next() else { break }
                confirmed += 1
                if alreadySaved { skipped += 1 }
                await progress(TransferProgress(confirmed: confirmed, skipped: skipped))
            }
        }
    }

    private func receivedPhotos(
        session: URLSession, pairing: DesktopPairing, captureSet: String
    ) async throws -> Set<String>? {
        let request = try request(pairing: pairing, path: "v1/photos/received", captureSet: captureSet)
        let (data, response) = try await session.data(for: request)
        if (response as? HTTPURLResponse)?.statusCode == 404 { return nil }
        try validate(response, data: data)
        let result = try JSONDecoder().decode(ReceivedPhotos.self, from: data)
        guard result.projectId == pairing.projectId else {
            throw MobileError("The desktop project changed. Pair again.")
        }
        return result.hashes
    }

    private func request(pairing: DesktopPairing, path: String, captureSet: String) throws -> URLRequest {
        let url = try pairing.validatedURL().appendingPathComponent(path)
        var components = URLComponents(url: url, resolvingAgainstBaseURL: false)!
        components.queryItems = [URLQueryItem(name: "set", value: captureSet)]
        components.percentEncodedQuery = components.percentEncodedQuery?.replacingOccurrences(of: "+", with: "%2B")
        var request = URLRequest(url: components.url!)
        request.setValue("Bearer " + pairing.token, forHTTPHeaderField: "Authorization")
        return request
    }

    private func checksum(_ file: URL) throws -> String {
        try Task.checkCancellation()
        let size = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
        guard size > 0, size <= 40 * 1024 * 1024 else { throw MobileError("Photos must be no larger than 40 MB.") }
        let hash = SHA256.hash(data: try Data(contentsOf: file, options: .mappedIfSafe))
            .map { String(format: "%02x", $0) }.joined()
        try Task.checkCancellation()
        return hash
    }

    private func upload(file: URL, captureSet: String, pairing: DesktopPairing, session: URLSession, hash: String)
        async throws -> TransferReceipt
    {
        let operation = EchoLogOperation("desktop.upload", logger: logger)
        return try await operation.performAsync {
            var request = try request(pairing: pairing, path: "v1/photos", captureSet: captureSet)
            request.httpMethod = "POST"
            request.setValue(hash, forHTTPHeaderField: "X-Echo-Sha256")
            request.setValue(file.pathExtension.lowercased(), forHTTPHeaderField: "X-Echo-Extension")
            request.setValue("application/octet-stream", forHTTPHeaderField: "Content-Type")
            let (data, response) = try await session.upload(for: request, fromFile: file)
            try validate(response, data: data)
            let receipt = try JSONDecoder().decode(TransferReceipt.self, from: data)
            guard receipt.projectId == pairing.projectId, receipt.sha256 == hash else {
                throw MobileError("Desktop did not confirm this photo. Retry the transfer.")
            }
            return receipt
        }
    }

    private func makeSession(_ pairing: DesktopPairing, connecting: Bool = false) -> URLSession {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = connecting ? 5 : 120
        configuration.timeoutIntervalForResource = connecting ? 6 : 300
        return URLSession(
            configuration: configuration, delegate: PinnedSessionDelegate(pairing: pairing), delegateQueue: nil)
    }

    private func validate(_ response: URLResponse, data: Data) throws {
        guard let response = response as? HTTPURLResponse else { throw MobileError("No response from Echo desktop.") }
        logger.info("desktop.response", fields: ["status": String(response.statusCode), "bytes": String(data.count)])
        guard (200..<300).contains(response.statusCode) else {
            if response.statusCode == 401 { throw MobileError("Pairing expired. Scan the current code on your Mac.") }
            let detail = try? JSONDecoder().decode(String.self, from: data)
            throw MobileError(
                detail
                    ?? "Transfer failed (\(response.statusCode)). Keep Receive from iPhone open on your Mac and retry.")
        }
    }
}
