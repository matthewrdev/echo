import EchoDiagnostics
import XCTest

@testable import EchoQuickTransfer

final class QuickTransferSessionTests: XCTestCase {
    @MainActor
    func testMini3ProExtendedOpenFromFullFlyCapture() async throws {
        let transport = ScriptedDJIDatagrams()
        transport.requiredOpenPayload = DJIBytes.hex("05ff040000000201010000")
        transport.requiredConfirmationLength = 51
        transport.requireZeroHandshakeSequence = true
        transport.requireAcknowledgedWindow = true
        let session = DJIPhotoSession(
            transport: transport, identity: UUID().uuidString, logger: ProtocolRecordingLogger())
        defer { session.close() }
        try await session.open()
        let photos = try await session.nextPage()
        XCTAssertFalse(photos.isEmpty)
        XCTAssertEqual(transport.openRequests, 1)
        let capturedRequest = DJIBytes.hex("55180420eee9100040510205ff0400000002010100004a3b")
        XCTAssertTrue(
            transport.acceptedCommands.contains { packet in
                guard let envelope = DUMLFrame.decode(Array(packet.dropFirst(20))),
                    envelope.set == 0x51, envelope.command == 1
                else { return false }
                return Array(envelope.payload.prefix(capturedRequest.count)) == capturedRequest
            })
        XCTAssertEqual(transport.confirmationPayloads.first?.suffix(4), [0, 0, 0, 0])
    }

    @MainActor
    func testLostFirstCommandsAreRetransmittedWithoutChangingTheirSequenceOrContents() async throws {
        let transport = ScriptedDJIDatagrams()
        transport.requireAcknowledgedWindow = true
        transport.dropCommandPackets = 2
        let logger = ProtocolRecordingLogger()
        let session = DJIPhotoSession(transport: transport, identity: UUID().uuidString, logger: logger)
        defer { session.close() }
        try await session.open()
        let photos = try await session.nextPage()
        XCTAssertFalse(photos.isEmpty)
        XCTAssertEqual(transport.droppedCommands.count, 2)
        for packet in transport.droppedCommands {
            XCTAssertTrue(transport.acceptedCommands.contains(packet))
        }
        XCTAssertNotNil(logger.records["drone.protocol.commandsRetried"])
    }

    @MainActor
    func testMini3ProCapturedOpenAndConfirmationUseTheAnnouncedMediaEndpoint() async throws {
        let transport = ScriptedDJIDatagrams()
        transport.requiredOpenPayload = [5, 0xff, 4, 1, 0]
        transport.requiredConfirmationLength = 51
        transport.requireAcknowledgedWindow = true
        let logger = ProtocolRecordingLogger()
        let session = DJIPhotoSession(transport: transport, identity: UUID().uuidString, logger: logger)
        defer { session.close() }
        try await session.open()
        let photos = try await session.nextPage()
        XCTAssertFalse(photos.isEmpty)
        XCTAssertEqual(transport.openRequests, 3)
        XCTAssertEqual(transport.confirmationPayloads.first?.suffix(4), [0, 0, 0, 0])
        XCTAssertNotNil(logger.records["drone.mediaSession.endpointLearned"])
        XCTAssertNil(logger.records["drone.mediaSession.probingCatalogue"])
        // Exact inner request from the successful Mini 3 Pro DJI Fly capture.
        let capturedRequest = DJIBytes.hex("551204c7eee9100040510205ff040100736b")
        let requestPacket = try XCTUnwrap(
            transport.acceptedCommands.first { packet in
                guard let envelope = DUMLFrame.decode(Array(packet.dropFirst(20))),
                    envelope.set == 0x51, envelope.command == 1, envelope.payload.count >= 18
                else { return false }
                return Array(envelope.payload.prefix(18)) == capturedRequest
            })
        XCTAssertEqual(Array(requestPacket[18..<20]), [0, 0], "Use the captured command transport flags")
    }

    @MainActor
    func testExistingMediaAccessRequiresAValidatedCatalogueAndReturnsPrefetchedPageOnce() async throws {
        let transport = ScriptedDJIDatagrams()
        transport.ignoreOpenRequests = true
        transport.catalogueAvailableWithoutHandshake = true
        transport.requireAcknowledgedWindow = true
        let logger = ProtocolRecordingLogger()
        let session = DJIPhotoSession(transport: transport, identity: UUID().uuidString, logger: logger)
        defer { session.close() }
        try await session.open()
        XCTAssertEqual(transport.releases, 1)
        XCTAssertNotNil(logger.records["drone.mediaSession.catalogueAvailable"])
        let photos = try await session.nextPage()
        XCTAssertFalse(photos.isEmpty)
        XCTAssertEqual(transport.releases, 1, "The probed page should be delivered without another transfer")
        let duplicatePage = try await session.nextPage()
        XCTAssertTrue(duplicatePage.isEmpty)
        XCTAssertEqual(transport.releases, 2)
    }

    @MainActor
    func testNoChallengeAndNoCatalogueCannotReportAnOpenSession() async throws {
        let transport = ScriptedDJIDatagrams()
        transport.ignoreOpenRequests = true
        transport.holdCatalogue = true
        let session = DJIPhotoSession(
            transport: transport, identity: UUID().uuidString, logger: ProtocolRecordingLogger())
        do {
            try await session.open()
            XCTFail("Status packets alone do not prove media access")
        } catch {
            XCTAssertTrue(error.localizedDescription.contains("could not complete media negotiation"))
        }
        XCTAssertEqual(transport.releases, 1)
        XCTAssertTrue(transport.closed)
        XCTAssertFalse(session.hasMore)
        XCTAssertThrowsError(try session.checkConnection())
    }

    @MainActor
    func testAcknowledgesCoalescedHeartbeatWithoutUsingVideoWindowForCommands() async throws {
        let transport = ScriptedDJIDatagrams()
        // The Mini 3 Pro trace had video start 16936 and command seed 13608.
        transport.peerVideoWindowOffset = 3328
        transport.requireAcknowledgedWindow = true
        transport.dropFirstOpenRequest = true
        let logger = ProtocolRecordingLogger()
        let session = DJIPhotoSession(transport: transport, identity: UUID().uuidString, logger: logger)
        defer { session.close() }
        try await session.open()
        XCTAssertTrue(transport.windowAcknowledged)
        XCTAssertEqual(transport.openRequests, 2)
        let window = try XCTUnwrap(logger.records["drone.protocol.windowReady"]?.first)
        XCTAssertEqual(transport.firstCommandSequence, transport.commandBase &+ 8)
        XCTAssertEqual(window["baseMatched"], "true")
        XCTAssertEqual(window["firstCommandSequence"], transport.firstCommandSequence.map(String.init))
        XCTAssertGreaterThan(
            transport.identityPayloads.count, 1, "Continue announcing identity while retrying the media open")
    }

    @MainActor
    func testReadsTransferWindowsWhenStatusIncludesTelemetry() async throws {
        let transport = ScriptedDJIDatagrams()
        transport.peerVideoWindowOffset = 3328
        transport.heartbeatIncludesTelemetry = true
        transport.requireAcknowledgedWindow = true
        let session = DJIPhotoSession(
            transport: transport, identity: UUID().uuidString, logger: ProtocolRecordingLogger())
        defer { session.close() }
        try await session.open()
        let photos = try await session.nextPage()
        XCTAssertEqual(transport.firstCommandSequence, transport.commandBase &+ 8)
        XCTAssertFalse(photos.isEmpty)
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
        XCTAssertEqual(Array(beacon.prefix(4)), DJIBytes.hex("05040200"))
        XCTAssertEqual(Array(beacon[23..<39]), DJIBytes.hex("00010101000000000000010000010101"))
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
