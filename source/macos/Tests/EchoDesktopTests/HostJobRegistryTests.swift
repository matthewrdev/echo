import EchoJobs
import Foundation
import XCTest

final class HostJobRegistryTests: XCTestCase {
    func testAtomicReplacementAndRecoveryAfterMalformedRegistry() async throws {
        let home = URL.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: home, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: home) }
        let registry = HostJobRegistry(environment: ["ECHO_HOST_HOME": home.path], home: home)
        let file = home.appendingPathComponent("jobs.json")
        let missing = try await registry.read()
        XCTAssertTrue(missing.isEmpty)
        for state in ["queued", "paused"] {
            let content = """
                {"jobs":[{"id":"id","project":"p","state":"\(state)","submittedAt":"2026-12-20"}]}
                """
            try Data(content.utf8).write(to: file, options: .atomic)
            let jobs = try await registry.read()
            XCTAssertEqual(jobs.first?.state, state)
        }
        try Data("{".utf8).write(to: file, options: .atomic)
        do {
            _ = try await registry.read()
            XCTFail("Invalid registry was accepted")
        } catch is DecodingError {}
        try Data(#"{"jobs":[]}"#.utf8).write(to: file, options: .atomic)
        let recovered = try await registry.read()
        XCTAssertTrue(recovered.isEmpty)
    }
}
