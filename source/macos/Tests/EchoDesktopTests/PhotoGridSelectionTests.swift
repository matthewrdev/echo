import XCTest

@testable import EchoDesktop

final class PhotoGridSelectionTests: XCTestCase {
    private let tiles = [
        PhotoTileIdentifier(group: "A", photoID: "1"),
        PhotoTileIdentifier(group: "A", photoID: "2"),
        PhotoTileIdentifier(group: "B", photoID: "2"),
        PhotoTileIdentifier(group: "B", photoID: "3"),
        PhotoTileIdentifier(group: "Ungrouped", photoID: "4"),
    ]

    func testRangeUsesVisibleOrderAndKeepsOriginalAnchorAcrossGroups() {
        var selection = PhotoGridSelection()
        selection.select(tiles[1])
        selection.extend(to: tiles[4], in: tiles)
        XCTAssertEqual(selection.ids, ["2", "3", "4"])
        selection.extend(to: tiles[0], in: tiles)
        XCTAssertEqual(selection.ids, ["1", "2"])
        XCTAssertEqual(selection.focus, tiles[0])
        selection.extend(to: tiles[4], in: [tiles[1], tiles[4]])
        XCTAssertEqual(selection.ids, ["2", "4"])
        selection.extend(to: tiles[3], in: [tiles[3], tiles[4]])
        XCTAssertEqual(selection.ids, ["3"])
    }

    func testToggleRemovesDuplicateAcrossSetsAndPlainClickResets() {
        var selection = PhotoGridSelection()
        selection.select(tiles[1])
        selection.toggle(tiles[4], in: tiles)
        XCTAssertEqual(selection.ids, ["2", "4"])
        selection.toggle(tiles[2], in: tiles)
        XCTAssertEqual(selection.ids, ["4"])
        selection.toggle(tiles[4], in: tiles)
        XCTAssertNil(selection.focus)
        selection.extend(to: tiles[4], in: tiles)
        selection.select(tiles[0])
        XCTAssertEqual(selection.ids, ["1"])
    }
}
