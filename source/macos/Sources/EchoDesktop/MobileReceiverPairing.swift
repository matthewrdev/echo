import EchoMobile
import Foundation
import SystemConfiguration

struct MobileReceiverPairing: Decodable, Equatable {
    let version: Int
    let projectId: String
    let projectName: String
    let token: String
    let certificateSha256: String
    let addresses: [String]

    func code(address: String) throws -> String {
        var alternatives = [String]()
        if let name = SCDynamicStoreCopyLocalHostName(nil) as String?, let port = URL(string: address)?.port {
            alternatives.append("https://\(name).local:\(port)")
        }
        alternatives.append(contentsOf: addresses.filter { $0 != address }.prefix(2))
        return try DesktopPairing(
            projectId: projectId, projectName: projectName, address: address, token: token,
            certificateSha256: certificateSha256, alternateAddresses: alternatives
        ).encoded()
    }
}
