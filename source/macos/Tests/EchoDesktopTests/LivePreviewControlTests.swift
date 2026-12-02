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
        XCTAssertTrue(!FileManager.default.fileExists(atPath: root.appendingPathComponent("artifacts").path))
    }
}
