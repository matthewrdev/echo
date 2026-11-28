import XCTest

@testable import EchoQuickTransfer

final class QuickTransferSessionTests: XCTestCase {
    @MainActor
    func testSessionHandshakeCatalogueAndRelease() async throws {
        let transport = ScriptedDJIDatagrams()
        let session = DJIPhotoSession(transport: transport, identity: "00000000-0000-0000-0000-000000000000")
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
        let session = DJIPhotoSession(transport: transport, identity: "00000000-0000-0000-0000-000000000000")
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
