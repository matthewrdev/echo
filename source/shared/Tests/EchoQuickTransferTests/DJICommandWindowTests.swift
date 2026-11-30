import XCTest

@testable import EchoQuickTransfer

final class DJICommandWindowTests: XCTestCase {
    func testRetriesPreserveOrderAndStopAtAcknowledgedCursorAcrossWraparound() throws {
        var window = DJICommandWindow()
        let now = ContinuousClock.now
        try window.enqueue(sequence: 0xfff8, bytes: [1], now: now)
        try window.enqueue(sequence: 0, bytes: [2], now: now)
        try window.enqueue(sequence: 8, bytes: [3], now: now)
        XCTAssertTrue(window.retriesDue(at: now + .milliseconds(299)).isEmpty)
        XCTAssertEqual(window.retriesDue(at: now + .milliseconds(300)), [[1], [2], [3]])
        XCTAssertTrue(window.retriesDue(at: now + .milliseconds(301)).isEmpty)
        window.acknowledge(through: 0)
        window.acknowledge(through: 0xfff8)
        XCTAssertEqual(window.retriesDue(at: now + .milliseconds(600)), [[3]])
        window.acknowledge(through: 8)
        XCTAssertTrue(window.retriesDue(at: now + .seconds(1)).isEmpty)
    }

    func testUnacknowledgedCommandsHaveABoundedQueue() throws {
        var window = DJICommandWindow()
        for index in 0..<64 {
            try window.enqueue(sequence: UInt16(index * 8), bytes: [1], now: .now)
        }
        XCTAssertThrowsError(try window.enqueue(sequence: 512, bytes: [1], now: .now))
    }
}
