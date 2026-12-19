import EchoJobs
import XCTest

final class EchoHostContractTests: XCTestCase {
    func testJobsPreserveProjectPathsAndRecognizeTerminalStates() throws {
        for state in ["running", "queued", "paused", "cancelling", "cancelled", "completed", "failed"] {
            let input = """
                [{"id":"a","project":"/tmp/Cliff 1/Cliff.echo","state":"\(state)","submittedAt":"2026-12-19T01:00:00Z","progress":0.45,"pid":42,"arguments":[]}]
                """
            let jobs = try JSONDecoder().decode([EchoHostJob].self, from: Data(input.utf8))
            let job = try XCTUnwrap(jobs.first)
            XCTAssertEqual(job.projectURL.lastPathComponent, "Cliff.echo")
            XCTAssertEqual(job.progress, 0.45)
            XCTAssertEqual(job.isFinished, ["completed", "cancelled", "failed"].contains(state))
        }
    }

    func testWorkerStartAcceptsHostOffsetsAndFractionalSeconds() throws {
        for timestamp in ["2026-12-19T07:05:18.377154+00:00", "2026-12-19T07:05:18Z"] {
            let input = """
                {"id":"a","project":"Demo.echo","state":"running","submittedAt":"2026-12-19T07:00:00Z","startedAt":"\(timestamp)"}
                """
            let job = try JSONDecoder().decode(EchoHostJob.self, from: Data(input.utf8))
            XCTAssertNotNil(job.startDate)
        }
    }

    func testHostCanBeRunningWithPausedQueue() throws {
        let status = try JSONDecoder().decode(EchoHostStatus.self, from: Data(#"{"running":true,"paused":true}"#.utf8))
        XCTAssertTrue(status.running)
        XCTAssertTrue(status.paused)
    }
}
