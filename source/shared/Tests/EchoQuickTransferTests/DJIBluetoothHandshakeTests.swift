import XCTest

@testable import EchoQuickTransfer

final class DJIBluetoothHandshakeTests: XCTestCase {
    func testDeviceInformationMatchesCapturedLayoutWithoutSharingFlyIdentity() {
        let payload = DJIBluetoothHandshake.deviceInformation(identity: "12345678-1234-5678-9012-123456789012")
        XCTAssertEqual(payload.count, 24)
        XCTAssertEqual(payload, [1, 0x2b, 0x23, 0] + Array("12345678-1234-5678-".utf8) + [0])
    }

    func testShortIdentityDoesNotMoveTheTerminator() {
        let payload = DJIBluetoothHandshake.deviceInformation(identity: "echo")
        XCTAssertEqual(payload.count, 24)
        XCTAssertEqual(Array(payload[4..<8]), Array("echo".utf8))
        XCTAssertEqual(Array(payload[8..<24]), Array(repeating: 0, count: 16))
    }
}
