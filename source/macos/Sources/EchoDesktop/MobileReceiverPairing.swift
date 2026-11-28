import EchoMobile
import Foundation

struct MobileReceiverPairing: Decodable {
    let version: Int
    let projectId: String
    let projectName: String
    let token: String
    let certificateSha256: String
    let addresses: [String]

    func code(address: String) throws -> String {
        try DesktopPairing(
            projectId: projectId, projectName: projectName, address: address, token: token,
            certificateSha256: certificateSha256
        ).encoded()
    }
}
