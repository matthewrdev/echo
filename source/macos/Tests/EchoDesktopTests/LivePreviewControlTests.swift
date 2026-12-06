import Foundation
import XCTest

@testable import EchoDesktop

final class LivePreviewControlTests: XCTestCase {
    private func isolatedDefaults() throws -> UserDefaults {
        let suite = "EchoTests.\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: suite))
        addTeardownBlock { defaults.removePersistentDomain(forName: suite) }
        return defaults
    }

    private func projectRoot() throws -> URL {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        addTeardownBlock { try FileManager.default.removeItem(at: root) }
        return root
    }

    func testTogglesProcessorControlWithoutChangingSavedArtifacts() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let defaults = try isolatedDefaults()
        let control = LivePreviewControl(files: .default, defaults: defaults)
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
            XCTAssertEqual(LivePreviewControl(files: .default, defaults: defaults).mode(root: root.path), mode)
        }
        XCTAssertTrue(!FileManager.default.fileExists(atPath: root.appendingPathComponent("artifacts").path))
    }

    func testInheritedPreferenceSurvivesReopeningAndPublishesChangedGlobalDefault() throws {
        let root = try projectRoot()
        let defaults = try isolatedDefaults()
        let control = LivePreviewControl(files: .default, defaults: defaults)
        XCTAssertEqual(control.defaultMode, .full)
        control.defaultMode = .stages
        try control.synchronize(root: root.path)
        XCTAssertNil(control.overrideMode(root: root.path))
        XCTAssertEqual(try String(contentsOf: root.appendingPathComponent("work/output-mode")), "stages")

        let reopened = LivePreviewControl(files: .default, defaults: defaults)
        XCTAssertEqual(reopened.defaultMode, .stages)
        reopened.defaultMode = .full
        try reopened.synchronize(root: root.path)
        XCTAssertNil(reopened.overrideMode(root: root.path))
        XCTAssertEqual(try String(contentsOf: root.appendingPathComponent("work/output-mode")), "full")
        XCTAssertFalse(
            FileManager.default.fileExists(atPath: root.appendingPathComponent("work/live-previews.paused").path))
    }

    func testExistingProjectChoiceIsPreservedUntilUserReturnsToGlobalDefault() throws {
        let root = try projectRoot()
        let work = root.appendingPathComponent("work")
        try FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
        try Data("stages".utf8).write(to: work.appendingPathComponent("output-mode"))
        let control = LivePreviewControl(files: .default, defaults: try isolatedDefaults())
        control.defaultMode = .final
        try control.synchronize(root: root.path)
        XCTAssertEqual(control.overrideMode(root: root.path), .stages)
        XCTAssertEqual(try String(contentsOf: work.appendingPathComponent("output-mode")), "stages")

        try control.setOverride(nil, root: root.path)
        XCTAssertNil(control.overrideMode(root: root.path))
        XCTAssertEqual(control.mode(root: root.path), .final)
        XCTAssertEqual(try String(contentsOf: work.appendingPathComponent("output-mode")), "final")

        try control.setOverride(.full, root: root.path)
        control.defaultMode = .stages
        try control.synchronize(root: root.path)
        XCTAssertEqual(control.overrideMode(root: root.path), .full)
        XCTAssertEqual(try String(contentsOf: work.appendingPathComponent("output-mode")), "full")
    }

    func testLegacyPauseMarkerRemainsAnOverride() throws {
        let root = try projectRoot()
        let work = root.appendingPathComponent("work")
        try FileManager.default.createDirectory(at: work, withIntermediateDirectories: true)
        try Data().write(to: work.appendingPathComponent("live-previews.paused"))
        let control = LivePreviewControl(files: .default, defaults: try isolatedDefaults())
        control.defaultMode = .final
        try control.synchronize(root: root.path)
        XCTAssertEqual(control.overrideMode(root: root.path), .stages)
        XCTAssertEqual(try String(contentsOf: work.appendingPathComponent("output-mode")), "stages")
    }

    @MainActor
    func testWorkspaceDefaultChangesUpdateProcessorUnlessProjectOverridesIt() throws {
        let root = try projectRoot()
        let defaults = try isolatedDefaults()
        let workspace = WorkspaceViewModel(
            client: CLIProjectClient(cli: TestDefaultsResetCLIClient()), project: root.path,
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard(),
            previewControl: LivePreviewControl(files: .default, defaults: defaults))

        workspace.setDefaultOutputMode(.final)
        XCTAssertNil(workspace.outputModeOverride)
        XCTAssertEqual(workspace.outputMode, .final)
        XCTAssertEqual(try String(contentsOf: root.appendingPathComponent("work/output-mode")), "final")

        workspace.setOutputModeOverride(.stages)
        workspace.setDefaultOutputMode(.full)
        XCTAssertEqual(workspace.outputModeOverride, .stages)
        XCTAssertEqual(workspace.outputMode, .stages)
        XCTAssertEqual(try String(contentsOf: root.appendingPathComponent("work/output-mode")), "stages")

        workspace.setOutputModeOverride(nil)
        XCTAssertEqual(workspace.outputMode, .full)
        XCTAssertEqual(try String(contentsOf: root.appendingPathComponent("work/output-mode")), "full")
        XCTAssertNil(workspace.errorMessage)
    }
}
