import AppKit
import SwiftUI
import XCTest

@testable import EchoDesktop

final class DepthRangePreviewTests: XCTestCase {
    @MainActor
    func testSavedAlignmentPreviewRendersWhenRequested() async throws {
        try WindowedTests.requireOptIn()
        let environment = ProcessInfo.processInfo.environment
        guard let root = environment["ECHO_TEST_TRACE_PROJECT"], let cli = environment["ECHO_TEST_CLI"],
            let output = environment["ECHO_TEST_RENDER_DIR"]
        else { throw XCTSkip("Set a saved project and processor to inspect the native depth preview.") }
        let client = CLIProjectClient(cli: ProcessCLIClient(executable: URL(fileURLWithPath: cli)))
        let domain = "echo-depth-preview-test-\(UUID())"
        let defaults = try XCTUnwrap(UserDefaults(suiteName: domain))
        defer { defaults.removePersistentDomain(forName: domain) }
        let workspace = WorkspaceViewModel(
            client: client, project: root,
            logReader: RunLogReader(formatter: RunEventFormatter()), eventFormatter: RunEventFormatter(),
            recentProjectStore: UserDefaultsRecentProjectStore(defaults: defaults), clipboard: SystemTextClipboard())
        await workspace.reload()
        XCTAssertNotNil(workspace.depthRangeAlignmentRunID)
        let settings = try XCTUnwrap(workspace.inspection?.project.settings)
        let preview = try await workspace.estimateDepthRange(settings: settings)
        XCTAssertGreaterThan(preview.imageCount, 0)
        XCTAssertNotNil(preview.overallRange)
        var manual = settings
        manual.depthRangeAutomatic = false
        manual.depthNear = 5
        manual.depthFar = 25
        manual.subjectDistanceMode = .off
        let manualPreview = try await workspace.estimateDepthRange(settings: manual)
        XCTAssertEqual(manualPreview.nearMinimum, 5)
        XCTAssertEqual(manualPreview.farMaximum, 25)
        let view = NSHostingView(
            rootView:
                VStack(alignment: .leading, spacing: 18) {
                    Toggle("Automatic depth range", isOn: .constant(true))
                    Divider()
                    DepthRangePreviewView(workspace: workspace, settings: settings)
                }.padding(24).frame(width: 740, height: 300)
                .environment(\.colorScheme, .light).background(Color.white))
        view.frame = NSRect(x: 0, y: 0, width: 740, height: 300)
        let window = NSWindow(contentRect: view.frame, styleMask: [.borderless], backing: .buffered, defer: false)
        window.contentView = view
        defer { window.contentView = nil }
        view.layoutSubtreeIfNeeded()
        try await Task.sleep(for: .seconds(3))
        view.layoutSubtreeIfNeeded()
        let bitmap = try XCTUnwrap(view.bitmapImageRepForCachingDisplay(in: view.bounds))
        view.cacheDisplay(in: view.bounds, to: bitmap)
        try FileManager.default.createDirectory(atPath: output, withIntermediateDirectories: true)
        try XCTUnwrap(bitmap.representation(using: .png, properties: [:])).write(
            to: URL(fileURLWithPath: output).appendingPathComponent("depth-range-preview.png"))
    }

    func testMetricEstimateDisplaysEnvelopeAndKeepsPerPhotoBounds() throws {
        let preview = try decode(isMetric: true)
        XCTAssertEqual(preview.unit, "m")
        XCTAssertEqual(preview.imageCount, 290)
        XCTAssertEqual(preview.nearMaximum, 45.87)
        XCTAssertEqual(preview.farMinimum, 4.93)
        XCTAssertEqual(preview.overallRange, preview.range(1.425, 181.77))
    }

    func testUnscaledAlignmentDoesNotClaimMetres() throws {
        let preview = try decode(isMetric: false)
        XCTAssertEqual(preview.unit, "scene units")
        XCTAssertTrue(try XCTUnwrap(preview.overallRange).hasSuffix("scene units"))
    }

    func testUnavailableAlignmentHasNoFabricatedRange() throws {
        let preview = try JSONDecoder().decode(
            DepthRangePreview.self,
            from: Data(
                """
                {"alignmentRunId":null,"unavailableReason":"Run alignment first.","isMetric":false,
                 "imageCount":0,"nearMinimum":null,"nearMaximum":null,"farMinimum":null,"farMaximum":null,
                 "subjectDistanceLimit":null,"subjectDistanceSource":""}
                """.utf8))
        XCTAssertNil(preview.overallRange)
        XCTAssertEqual(preview.unavailableReason, "Run alignment first.")
    }

    private func decode(isMetric: Bool) throws -> DepthRangePreview {
        try JSONDecoder().decode(
            DepthRangePreview.self,
            from: Data(
                """
                {"alignmentRunId":"saved-alignment","unavailableReason":null,"isMetric":\(isMetric),
                 "imageCount":290,"nearMinimum":1.425,"nearMaximum":45.87,"farMinimum":4.93,"farMaximum":181.77,
                 "subjectDistanceLimit":181.77,"subjectDistanceSource":"automatic"}
                """.utf8))
    }
}
