import Foundation
import XCTest

@testable import EchoQuickTransfer

final class QuickTransferPhotoFilterTests: XCTestCase {
    func testTimeRangeIncludesBoundariesAndExcludesUnknownDates() {
        let start = Date(timeIntervalSince1970: 100)
        let end = Date(timeIntervalSince1970: 200)
        let filter = QuickTransferPhotoFilter(start: start, end: end)
        for timestamp in [100.0, 150, 200] {
            XCTAssertTrue(filter.includes(photo(date: Date(timeIntervalSince1970: timestamp)), location: nil))
        }
        for timestamp in [99.0, 201] {
            XCTAssertFalse(filter.includes(photo(date: Date(timeIntervalSince1970: timestamp)), location: nil))
        }
        XCTAssertFalse(filter.includes(photo(date: nil), location: nil))
        XCTAssertTrue(QuickTransferPhotoFilter().includes(photo(date: nil), location: nil))
    }

    func testLocationRangeCrossesDateLineAndRequiresBothFiltersToMatch() {
        let center = QuickTransferPhotoLocation(latitude: 0, longitude: 179.999)
        let nearby = QuickTransferPhotoLocation(latitude: 0, longitude: -179.999)
        let far = QuickTransferPhotoLocation(latitude: 0, longitude: -179)
        let filter = QuickTransferPhotoFilter(
            start: Date(timeIntervalSince1970: 100), center: center, radiusMeters: 500)
        XCTAssertEqual(center.distance(to: nearby), 222.39, accuracy: 0.1)
        XCTAssertTrue(filter.includes(photo(date: Date(timeIntervalSince1970: 100)), location: nearby))
        XCTAssertFalse(filter.includes(photo(date: Date(timeIntervalSince1970: 99)), location: nearby))
        XCTAssertFalse(filter.includes(photo(date: Date(timeIntervalSince1970: 100)), location: far))
        XCTAssertFalse(filter.includes(photo(date: Date(timeIntervalSince1970: 100)), location: nil))
    }

    private func photo(date: Date?) -> QuickTransferPhoto {
        QuickTransferPhoto(id: 1, byteCount: 100, capturedAt: date)
    }
}
