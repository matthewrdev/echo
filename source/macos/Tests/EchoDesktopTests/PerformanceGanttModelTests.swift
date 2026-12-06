import AppKit
import SwiftUI
import XCTest

@testable import EchoDesktop

final class PerformanceGanttModelTests: XCTestCase {
    func testOverlappingCallsMergeCoverageAndPreserveIdleGaps() throws {
        let model = try model([
            span(1, "mesh", .stage, 0, 1000),
            span(2, "Collapse edges", .operation, 10, 30, parent: 1),
            span(3, "Collapse edges", .operation, 20, 30, parent: 1),
            span(4, "Collapse edges", .operation, 70, 10, parent: 1),
        ])
        let row = try XCTUnwrap(model.steps(in: model.stages[0]).first)
        XCTAssertEqual(row.coveredMilliseconds, 50)
        XCTAssertEqual(row.totalMilliseconds, 70)
        XCTAssertEqual(
            row.intervals, [PerformanceInterval(start: 10, end: 50), PerformanceInterval(start: 70, end: 80)])
    }

    func testLegacyLoadingWrapperIsExcludedButItsChildrenRemain() throws {
        let model = try model([
            span(1, "mesh", .stage, 0, 1000),
            span(2, "Load inputs", .operation, 10, 900, parent: 1),
            span(3, "mesh", .checkpoint, 11, 899, parent: 2),
            span(4, "Extract surface", .operation, 20, 400, parent: 3),
            span(5, "Collapse edges", .operation, 420, 450, parent: 3),
        ])
        XCTAssertTrue(model.hasLegacyWrapper(in: "mesh"))
        XCTAssertEqual(model.steps(in: model.stages[0]).map(\.title), ["Extract surface", "Collapse edges"])
    }

    func testRealLoadingIntervalsAndZeroDurationsArePreserved() throws {
        let model = try model([
            span(1, "mesh", .stage, 0, 1000),
            span(2, "Load inputs", .operation, 10, 0, parent: 1),
        ])
        XCTAssertFalse(model.hasLegacyWrapper(in: "mesh"))
        let row = try XCTUnwrap(model.steps(in: model.stages[0]).first)
        XCTAssertEqual(row.coveredMilliseconds, 0)
        XCTAssertEqual(row.intervals.count, 1)
    }

    func testMissingIntervalsDoNotBecomeFabricatedBars() throws {
        let statistic = PerformanceStatistic(
            stage: "mesh", name: "Collapse edges", kind: .operation, backend: .cpu,
            count: 3, reusedCount: 0, failedCount: 0, totalMilliseconds: 700, maximumMilliseconds: 300,
            gpuMilliseconds: nil, items: 0, bytes: 0, busyMilliseconds: 500)
        let model = try model([span(1, "mesh", .stage, 0, 1000)], statistics: [statistic])
        let row = try XCTUnwrap(model.steps(in: model.stages[0]).first)
        XCTAssertTrue(row.intervals.isEmpty)
        XCTAssertTrue(row.incomplete)
        XCTAssertFalse(row.lowerBound)
        XCTAssertEqual(row.coveredMilliseconds, 500)
        XCTAssertEqual(row.totalMilliseconds, 700)
    }

    func testIncompleteCoverageIsClearlyALowerBound() throws {
        let statistic = PerformanceStatistic(
            stage: "mesh", name: "Collapse edges", kind: .operation, backend: .cpu,
            count: 3, reusedCount: 0, failedCount: 0, totalMilliseconds: 700, maximumMilliseconds: 300,
            gpuMilliseconds: nil, items: 0, bytes: 0)
        let model = try model(
            [
                span(1, "mesh", .stage, 100, 200),
                span(2, "Collapse edges", .operation, 90, 30, parent: 1),
            ], statistics: [statistic])
        let row = try XCTUnwrap(model.steps(in: model.stages[0]).first)
        XCTAssertEqual(row.coveredMilliseconds, 20)
        XCTAssertTrue(row.lowerBound)
        XCTAssertTrue(row.durationLabel.hasPrefix("≥"))
    }

    func testReusedStageKeepsThisAttemptDuration() throws {
        let model = try model([span(1, "mesh", .stage, 100, 5, status: .reused)])
        XCTAssertEqual(model.stages[0].status, .reused)
        XCTAssertEqual(model.stages[0].coveredMilliseconds, 5)
        XCTAssertEqual(model.stages[0].intervals, [PerformanceInterval(start: 100, end: 105)])
    }

    @MainActor
    func testNativeGanttRendersSavedTraceWhenRequested() throws {
        try WindowedTests.requireOptIn()
        let environment = ProcessInfo.processInfo.environment
        guard let input = environment["ECHO_TEST_GANTT_TRACE"], let output = environment["ECHO_TEST_GANTT_IMAGE"] else {
            throw XCTSkip("Set trace and image paths to render a saved performance trace.")
        }
        let document = try JSONDecoder().decode(
            PerformanceTraceDocument.self, from: Data(contentsOf: URL(fileURLWithPath: input)))
        let view = PerformanceGanttView(timeline: PerformanceGanttModel(document: document)).padding(18)
            .background(Color(nsColor: .windowBackgroundColor)).environment(\.colorScheme, .light)
        let host = NSHostingView(rootView: view)
        host.frame = NSRect(x: 0, y: 0, width: 1280, height: 850)
        let window = NSWindow(contentRect: host.frame, styleMask: [.titled], backing: .buffered, defer: false)
        window.contentView = host
        window.orderFront(nil)
        host.layoutSubtreeIfNeeded()
        RunLoop.current.run(until: Date().addingTimeInterval(0.2))
        let bitmap = try XCTUnwrap(host.bitmapImageRepForCachingDisplay(in: host.bounds))
        host.cacheDisplay(in: host.bounds, to: bitmap)
        let data = try XCTUnwrap(bitmap.representation(using: .png, properties: [:]))
        try data.write(to: URL(fileURLWithPath: output))
        window.orderOut(nil)
        XCTAssertGreaterThan(data.count, 1000)
    }

    private func model(_ spans: [PerformanceSpan], statistics: [PerformanceStatistic] = []) throws
        -> PerformanceGanttModel
    {
        let fixture = try PerformanceTraceFixture.document(id: "gantt", run: "run", second: 1, duration: 1000)
        return PerformanceGanttModel(
            document: PerformanceTraceDocument(
                schemaVersion: 1, summary: fixture.summary, spans: spans, statistics: statistics))
    }

    private func span(
        _ id: Int64, _ name: String, _ kind: PerformanceSpanKind, _ start: Double, _ duration: Double,
        parent: Int64? = nil, status: PerformanceStatus = .completed
    ) -> PerformanceSpan {
        PerformanceSpan(
            id: id, parentId: parent, stage: "mesh", name: name, kind: kind, backend: .cpu, status: status,
            threadId: 1, startMilliseconds: start, durationMilliseconds: duration, gpuMilliseconds: nil,
            items: nil, totalItems: nil, unit: "items", bytes: 0, detail: nil)
    }
}
