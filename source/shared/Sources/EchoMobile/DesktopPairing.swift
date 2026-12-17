import Foundation

public struct DesktopPairing: Codable, Equatable, Sendable {
    public let version: Int
    public let projectId: String
    public let projectName: String
    public let address: String
    public let alternateAddresses: [String]?
    public let token: String
    public let certificateSha256: String

    public init(
        projectId: String, projectName: String, address: String, token: String, certificateSha256: String,
        alternateAddresses: [String]? = nil
    ) {
        self.version = 1
        self.projectId = projectId
        self.projectName = projectName
        self.address = address
        self.alternateAddresses = alternateAddresses
        self.token = token
        self.certificateSha256 = certificateSha256
    }

    public static func decodeCode(_ code: String) throws -> DesktopPairing {
        guard let candidate = try? JSONDecoder().decode(Self.self, from: Data(code.utf8)) else {
            throw MobileError("Scan or paste the pairing code from Echo on your Mac.")
        }
        _ = try candidate.validatedURL()
        return candidate
    }

    func selecting(_ endpoint: String) -> DesktopPairing {
        var others = [address]
        for value in (alternateAddresses ?? []).prefix(3) where !others.contains(value) {
            others.append(value)
        }
        others.removeAll { $0 == endpoint }
        return DesktopPairing(
            projectId: projectId, projectName: projectName, address: endpoint, token: token,
            certificateSha256: certificateSha256, alternateAddresses: others.isEmpty ? nil : others)
    }

    public func matches(linkedProjectID: String?) -> Bool {
        !projectId.isEmpty && projectId == linkedProjectID
    }

    public func validatedURL() throws -> URL {
        guard version == 1, !projectId.isEmpty,
            token.count == 64, certificateSha256.count == 64,
            token.allSatisfy({ "0123456789abcdef".contains($0) }),
            certificateSha256.allSatisfy({ "0123456789abcdef".contains($0) }),
            let url = URL(string: address), url.scheme == "https",
            let host = url.host, !host.isEmpty, url.port != nil,
            url.user == nil, url.password == nil, url.query == nil, url.fragment == nil,
            url.path.isEmpty || url.path == "/"
        else { throw MobileError("This is not an Echo pairing code. Open Receive from iPhone on your Mac.") }
        return url
    }

    public func encoded() throws -> String {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys, .withoutEscapingSlashes]
        return String(decoding: try encoder.encode(self), as: UTF8.self)
    }
}
