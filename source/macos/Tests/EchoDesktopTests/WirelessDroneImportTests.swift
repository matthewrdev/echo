import EchoDiagnostics
import EchoDrone
import EchoQuickTransfer
import XCTest

@testable import EchoDesktop

final class WirelessDroneImportTests: XCTestCase {
    @MainActor
    func testWirelessDownloadFeedsExistingGroupingAndCleansOnlyStaging() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let drone = ScriptedWirelessDrone()
        let first = QuickTransferPhoto(id: 1, byteCount: 4, capturedAt: Date())
        let second = QuickTransferPhoto(id: 0x4000_0001, byteCount: 4, capturedAt: Date())
        drone.pages = [[first], [second]]
        let model = makeModel(drone, root: root)
        model.scan()
        try await wait(model)
        model.connect(try XCTUnwrap(model.devices.first))
        try await wait(model)
        XCTAssertTrue(model.connected)
        XCTAssertTrue(model.hasMore)
        XCTAssertLessThan(
            try XCTUnwrap(drone.calls.firstIndex(of: "wifi")), try XCTUnwrap(drone.calls.firstIndex(of: "open")))
        model.more()
        try await wait(model)
        XCTAssertFalse(model.hasMore)
        model.selection = [first.id, second.id]
        model.downloadSelected()
        try await wait(model)
        let source = try XCTUnwrap(model.source)
        XCTAssertEqual(source.origin, .wirelessDownload)
        let reader = DroneSourceReader()
        XCTAssertTrue(reader.isConnected(source))
        let scan = try reader.scan(source)
        XCTAssertEqual(scan.photos.count, 2)
        XCTAssertEqual(Set(scan.photos.map { $0.id.lastPathComponent }), ["1.jpg", "1073741825.jpg"])
        for photo in scan.photos { try reader.validate(photo.file, on: source) }
        let grouping = DroneImportGrouping()
        XCTAssertEqual(grouping.entries(for: scan.photos).count, 2)
        XCTAssertTrue(
            grouping.suggest(scan.photos).groups.isEmpty, "Photos without GPS remain available for manual grouping")
        XCTAssertFalse(model.connected)
        model.reset()
        XCTAssertFalse(reader.isConnected(source))
    }

    @MainActor
    func testPartialDownloadRemainsReviewableAfterFailure() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let drone = ScriptedWirelessDrone()
        drone.pages = [
            [
                QuickTransferPhoto(id: 1, byteCount: 4, capturedAt: nil),
                QuickTransferPhoto(id: 2, byteCount: 4, capturedAt: nil),
            ]
        ]
        drone.failDownload = 2
        let model = makeModel(drone, root: root)
        model.connect(QuickTransferDevice(id: UUID(), name: "DJI test"))
        try await wait(model)
        model.selection = [1, 2]
        model.downloadSelected()
        try await wait(model)
        XCTAssertNotNil(model.error)
        XCTAssertNil(model.source)
        XCTAssertTrue(model.canReviewDownloads)
        model.reviewDownloads()
        let source = try XCTUnwrap(model.source)
        XCTAssertEqual(try DroneSourceReader().scan(source).photos.count, 1)
        model.reset()
    }

    @MainActor
    func testCancelledDownloadCannotWriteItsLateResponse() async throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let drone = ScriptedWirelessDrone()
        drone.pages = [[QuickTransferPhoto(id: 1, byteCount: 4, capturedAt: nil)]]
        drone.holdDownload = true
        let model = makeModel(drone, root: root)
        model.connect(QuickTransferDevice(id: UUID(), name: "DJI test"))
        try await wait(model)
        model.selection = [1]
        model.downloadSelected()
        while !drone.didRequestDownload { await Task.yield() }
        model.cancel()
        drone.finishDownload()
        try await wait(model)
        XCTAssertNil(model.source)
        XCTAssertFalse(model.canReviewDownloads)
        XCTAssertFalse(model.connected)
        model.reset()
        XCTAssertTrue(try FileManager.default.contentsOfDirectory(atPath: root.path).isEmpty)
    }

    @MainActor
    private func makeModel(_ drone: ScriptedWirelessDrone, root: URL) -> WirelessDroneImportModel {
        WirelessDroneImportModel(
            bluetooth: drone, wifi: drone, session: drone, downloader: drone,
            downloads: WirelessDroneDownloadStore(files: .default, root: root, reader: DroneSourceReader()),
            logger: ConsoleEchoLogger(subsystem: "echo.tests"))
    }

    @MainActor
    private func wait(_ model: WirelessDroneImportModel) async throws {
        let deadline = ContinuousClock.now + .seconds(5)
        while model.busy {
            guard ContinuousClock.now < deadline else { throw NSError(domain: "TestTimeout", code: 1) }
            try await Task.sleep(for: .milliseconds(1))
        }
    }
}
