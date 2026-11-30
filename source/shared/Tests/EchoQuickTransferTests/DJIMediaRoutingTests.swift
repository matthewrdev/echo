import XCTest

@testable import EchoQuickTransfer

final class DJIMediaRoutingTests: XCTestCase {
    func testLearnsPeerFromBroadcastAndAddressesRepliesWithoutReusingCapturedIDs() throws {
        var routing = DJIMediaRouting(localID: 0x1122_3344)
        XCTAssertTrue(routing.observe(beacon(destination: .max)))
        let identity = routing.trailer(broadcast: true)
        XCTAssertEqual(identity.count, 22)
        XCTAssertEqual(DJIBytes.integer(identity, 0), 0x1122_3344)
        XCTAssertEqual(DJIBytes.integer(identity, 9), UInt32.max)
        XCTAssertEqual(identity[14], 0x82)
        let request = routing.trailer(broadcast: false)
        XCTAssertEqual(DJIBytes.integer(request, 9), 0x5566_7788)
        XCTAssertEqual(request[14], 0xe2)
        XCTAssertEqual(DJIBytes.integer(request, 5), 1)
        XCTAssertEqual(DJIBytes.integer(routing.trailer(broadcast: true), 5), 1)
        XCTAssertEqual(DJIBytes.integer(routing.trailer(broadcast: false), 5), 2)
    }

    func testRejectsAnotherClientsEnvelopeAndCorruptInnerFrame() {
        var routing = DJIMediaRouting(localID: 0x1122_3344)
        XCTAssertFalse(routing.observe(beacon(destination: 0x9988_7766)))
        XCTAssertNil(routing.peerID)
        let valid = beacon(destination: .max)
        var corrupted = valid.payload
        corrupted[11] ^= 1
        XCTAssertFalse(routing.observe(DUMLFrame(set: 0x51, command: 1, payload: corrupted)))
        XCTAssertFalse(routing.observe(DUMLFrame(set: 0x51, command: 1, payload: [])))
        XCTAssertTrue(routing.observe(beacon(destination: 0x1122_3344)))
    }

    func testEnvelopeCounterDoesNotRepeatAfter255Messages() {
        var routing = DJIMediaRouting(localID: 0x1122_3344)
        for _ in 0..<255 { _ = routing.trailer(broadcast: false) }
        XCTAssertEqual(DJIBytes.integer(routing.trailer(broadcast: false), 5), 256)
    }

    private func beacon(destination: UInt32) -> DUMLFrame {
        let inner = DUMLFrame(sender: 0xe9, receiver: 0xee, flags: 0, set: 0x51, command: 0x13, payload: [0]).encoded()
        var tail = DJIBytes.hex("887766550202000000ffffffff01e200000000000000")
        tail.replaceSubrange(9..<13, with: DJIBytes.littleEndian(destination))
        return DUMLFrame(sender: 0x27, receiver: 0xee, flags: 0, set: 0x51, command: 1, payload: inner + tail)
    }
}
