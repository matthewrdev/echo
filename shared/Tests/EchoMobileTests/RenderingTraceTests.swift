import EchoMobile
import XCTest

final class RenderingTraceTests: XCTestCase {
    func testTraceUsesMicrosecondsAndSeparatesFrameIntervalsFromCpuWork() throws {
        let document = RenderingTraceDocument(samples: [
            RenderingFrameSample(elapsedSeconds: 0.05, frameIntervalMilliseconds: 20, cpuSubmissionMilliseconds: 2.5)
        ])
        let data = try JSONEncoder().encode(document)
        let json = try XCTUnwrap(JSONSerialization.jsonObject(with: data) as? [String: Any])
        let events = try XCTUnwrap(json["traceEvents"] as? [[String: Any]])
        XCTAssertEqual(events.count, 2)
        XCTAssertEqual(events[0]["ph"] as? String, "X")
        XCTAssertEqual(events[0]["ts"] as? Double, 30_000)
        XCTAssertEqual(events[0]["dur"] as? Double, 20_000)
        XCTAssertEqual(events[1]["ts"] as? Double, 50_000)
        XCTAssertEqual(events[1]["dur"] as? Double, 2_500)
        XCTAssertNotEqual(events[0]["tid"] as? Int, events[1]["tid"] as? Int)
        XCTAssertFalse(events.contains { ($0["name"] as? String)?.contains("GPU") == true })
    }
}
