import EchoJobs
import Foundation

@testable import EchoDesktop

final class TestHostCLI: CLIClient {
    var submissions: [[String]] = []
    var states: [String: String] = [:]

    func readJobs() throws -> [EchoHostJob] {
        let data = try JSONSerialization.data(withJSONObject: states.keys.map(record))
        return try JSONDecoder().decode([EchoHostJob].self, from: data)
    }

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        if arguments.starts(with: ["jobs", "submit"]), let flag = arguments.firstIndex(of: "--job-id") {
            submissions.append(arguments)
            let id = arguments[flag + 1]
            states[id] = "queued"
            return try JSONSerialization.data(withJSONObject: record(id))
        }
        if arguments.suffix(2) == ["project", "info"] {
            return Data(
                #"{"id":"p","name":"Project","revision":1,"images":[],"settings":{},"hints":[],"catalog":\#(ProjectFixture.catalogJSON)}"#
                    .utf8)
        }
        if arguments.starts(with: ["jobs", "cancel"]), let id = arguments.last {
            states[id] = "cancelled"
            return Data()
        }
        throw CLIError(message: "Unexpected command")
    }

    private func record(_ id: String) -> [String: String] {
        ["id": id, "project": "/project", "state": states[id]!, "submittedAt": "2026-12-20", "message": "Queued"]
    }
}
