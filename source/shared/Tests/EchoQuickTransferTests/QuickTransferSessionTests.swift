import EchoDiagnostics
import XCTest

@testable import EchoQuickTransfer

final class QuickTransferSessionTests: XCTestCase {
    @MainActor
    func testAcknowledgesCoalescedHeartbeatAndUsesPeerWindowBeforeMediaCommands() async throws {
        let transport = ScriptedDJIDatagrams()
        transport.peerChannelOffset = 128
        transport.requireAcknowledgedWindow = true
        transport.dropFirstOpenRequest = true
        let logger = ProtocolRecordingLogger()
        let session = DJIPhotoSession(transport: transport, identity: UUID().uuidString, logger: logger)
        defer { session.close() }
        try await session.open()
        XCTAssertTrue(transport.windowAcknowledged)
        XCTAssertEqual(transport.openRequests, 2)
        let window = try XCTUnwrap(logger.records["drone.protocol.windowReady"]?.first)
        XCTAssertEqual(window["baseMatched"], "false")
        XCTAssertEqual(window["firstCommandSequence"], transport.firstCommandSequence.map(String.init))
        XCTAssertEqual(
            transport.identityPayloads.count, 1, "Do not interleave identity beacons into session negotiation")
    }

    @MainActor
    func testMediaIdentityUsesCapturedNineteenByteFieldAndFixedCounterOffsets() async throws {
        let transport = ScriptedDJIDatagrams()
        let identity = "12345678-1234-5678-9012-123456789012"
        let session = DJIPhotoSession(
            transport: transport, identity: identity, logger: ConsoleEchoLogger(subsystem: "echo.tests"))
        defer { session.close() }
        try await session.open()
        let beacon = try XCTUnwrap(transport.identityPayloads.first)
        // The captured 0x51/0x13 DUML frame is 68 bytes: 13 bytes framing plus 55 bytes payload.
        XCTAssertEqual(beacon.count, 55)
        XCTAssertEqual(Array(beacon[4..<23]), Array("12345678-1234-5678-".utf8))
        XCTAssertEqual(Array(beacon[23..<39]), DJIBytes.hex("00040104000000000000010000010101"))
        XCTAssertEqual(Array(beacon[39..<43]), [1, 0, 0, 0])
        XCTAssertEqual(Array(beacon[43..<47]), [0xf4, 1, 0, 0])
        XCTAssertEqual(Array(beacon[47..<55]), DJIBytes.hex("0000e00c00000000"))
        let confirmation = try XCTUnwrap(transport.confirmationPayloads.first)
        XCTAssertEqual(Array(confirmation[3..<22]), Array(beacon[4..<23]))
        XCTAssertEqual(Array(confirmation[22..<26]), [0, 0, 0, 0x11])
    }

    @MainActor
    func testShortIdentityIsPaddedWithoutMovingProtocolFields() async throws {
        let transport = ScriptedDJIDatagrams()
        let session = DJIPhotoSession(
            transport: transport, identity: "echo", logger: ConsoleEchoLogger(subsystem: "echo.tests"))
        defer { session.close() }
        try await session.open()
        let beacon = try XCTUnwrap(transport.identityPayloads.first)
        XCTAssertEqual(beacon.count, 55)
        XCTAssertEqual(Array(beacon[4..<8]), Array("echo".utf8))
        XCTAssertEqual(Array(beacon[8..<23]), Array(repeating: 0, count: 15))
    }

    @MainActor
    func testSessionHandshakeCatalogueAndRelease() async throws {
        let transport = ScriptedDJIDatagrams()
        let session = DJIPhotoSession(
            transport: transport, identity: "00000000-0000-0000-0000-000000000000",
            logger: ConsoleEchoLogger(subsystem: "echo.tests"))
        defer { session.close() }
        try await session.open()
        let photos = try await session.nextPage()
        XCTAssertEqual(photos.first { $0.id == 6_553_771 }?.byteCount, 11_689_984)
        XCTAssertEqual(transport.releases, 1)
        let duplicatePage = try await session.nextPage()
        XCTAssertTrue(duplicatePage.isEmpty)
        XCTAssertFalse(session.hasMore)
        XCTAssertEqual(transport.releases, 2)
    }

    @MainActor
    func testCancellingCatalogueReleasesItsSlotAndReconnectResetsState() async throws {
        let transport = ScriptedDJIDatagrams()
        let session = DJIPhotoSession(
            transport: transport, identity: "00000000-0000-0000-0000-000000000000",
            logger: ConsoleEchoLogger(subsystem: "echo.tests"))
        defer { session.close() }
        try await session.open()
        transport.holdCatalogue = true
        let request = Task { try await session.nextPage() }
        try await Task.sleep(for: .milliseconds(75))
        request.cancel()
        do {
            _ = try await request.value
            XCTFail("A cancelled catalogue request should throw")
        } catch is CancellationError {}
        XCTAssertEqual(transport.releases, 1)
        session.close()
        XCTAssertTrue(transport.closed)
        XCTAssertThrowsError(try session.checkConnection())
        transport.holdCatalogue = false
        try await session.open()
        let photos = try await session.nextPage()
        XCTAssertFalse(photos.isEmpty)
    }
}
