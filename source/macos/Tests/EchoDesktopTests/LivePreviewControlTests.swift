import Foundation
import XCTest

@testable import EchoDesktop

final class LivePreviewControlTests: XCTestCase {
    func testTogglesProcessorControlWithoutChangingSavedArtifacts() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let control = LivePreviewControl(files: .default)
        XCTAssertTrue(control.isEnabled(root: root.path))
        try control.setEnabled(false, root: root.path)
        XCTAssertTrue(!control.isEnabled(root: root.path))
        XCTAssertTrue(
            FileManager.default.fileExists(atPath: root.appendingPathComponent("work/live-previews.paused").path))
        try control.setEnabled(false, root: root.path)
        try control.setEnabled(true, root: root.path)
        XCTAssertTrue(control.isEnabled(root: root.path))
        try control.setEnabled(true, root: root.path)
        for mode in ProcessingOutputMode.allCases {
            try control.setMode(mode, root: root.path)
            XCTAssertEqual(control.mode(root: root.path), mode)
            XCTAssertEqual(control.isEnabled(root: root.path), mode == .full)
            XCTAssertEqual(LivePreviewControl(files: .default).mode(root: root.path), mode)
        }
        XCTAssertTrue(!FileManager.default.fileExists(atPath: root.appendingPathComponent("artifacts").path))
    }
}
