import EchoMobile
import XCTest

final class DesktopPairingTests: XCTestCase {
    func testPairingRoundTripAndUntrustedEndpoints() throws {
        let pairing = DesktopPairing(
            projectId: "project", projectName: "Wall", address: "https://192.168.1.2:1234",
            token: String(repeating: "a", count: 64), certificateSha256: String(repeating: "b", count: 64))
        XCTAssertEqual(try pairing.validatedURL().host, "192.168.1.2")
        XCTAssertEqual(try JSONDecoder().decode(DesktopPairing.self, from: Data(pairing.encoded().utf8)), pairing)
        let code = try pairing.encoded()
        for _ in 0..<50 {
            XCTAssertEqual(try pairing.encoded(), code)
        }
        for address in [
            "http://192.168.1.2:1234", "https://user:pass@host:1234", "https://host:1234/path",
            "https://host:1234?token=x",
        ] {
            let invalid = DesktopPairing(
                projectId: pairing.projectId, projectName: pairing.projectName, address: address, token: pairing.token,
                certificateSha256: pairing.certificateSha256)
            XCTAssertThrowsError(try invalid.validatedURL())
        }
    }
}
