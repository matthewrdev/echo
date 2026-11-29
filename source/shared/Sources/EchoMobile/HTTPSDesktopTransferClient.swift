import CryptoKit
import EchoDiagnostics
import Foundation

public struct HTTPSDesktopTransferClient: DesktopTransferClient {
    private let logger: any EchoLogging

    public init(logger: any EchoLogging) { self.logger = logger }

    public func project(pairing: DesktopPairing) async throws -> PairedProject {
        let operation = EchoLogOperation("desktop.project", logger: logger)
        return try await operation.performAsync {
            let url = try pairing.validatedURL().appendingPathComponent("v1/project")
            let session = makeSession(pairing)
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
        let operation = EchoLogOperation("desktop.upload", logger: logger)
        return try await operation.performAsync {
            let root = try pairing.validatedURL()
            let size = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
            guard size > 0, size <= 40 * 1024 * 1024 else { throw MobileError("Photos must be no larger than 40 MB.") }
            let hash = SHA256.hash(data: try Data(contentsOf: file, options: .mappedIfSafe))
                .map { String(format: "%02x", $0) }.joined()
            var components = URLComponents(
                url: root.appendingPathComponent("v1/photos"), resolvingAgainstBaseURL: false)!
            components.queryItems = [URLQueryItem(name: "set", value: captureSet)]
            var request = URLRequest(url: components.url!)
            request.httpMethod = "POST"
            request.setValue("Bearer " + pairing.token, forHTTPHeaderField: "Authorization")
            request.setValue(hash, forHTTPHeaderField: "X-Echo-Sha256")
            request.setValue(file.pathExtension.lowercased(), forHTTPHeaderField: "X-Echo-Extension")
            request.setValue(String(size), forHTTPHeaderField: "Content-Length")
            request.setValue("application/octet-stream", forHTTPHeaderField: "Content-Type")
            let session = makeSession(pairing)
            defer { session.invalidateAndCancel() }
            let (data, response) = try await session.upload(for: request, fromFile: file)
            try validate(response, data: data)
            let receipt = try JSONDecoder().decode(TransferReceipt.self, from: data)
            guard receipt.projectId == pairing.projectId, receipt.sha256 == hash else {
                throw MobileError("Desktop did not confirm this photo. Retry the transfer.")
            }
            return receipt
        }
    }

    private func makeSession(_ pairing: DesktopPairing) -> URLSession {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = 120
        configuration.timeoutIntervalForResource = 300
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
