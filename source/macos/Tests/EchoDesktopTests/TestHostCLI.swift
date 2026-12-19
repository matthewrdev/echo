import Foundation

@testable import EchoDesktop

final class TestHostCLI: CLIClient {
    var submissions: [[String]] = []
    var states: [String: String] = [:]

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        if arguments.starts(with: ["jobs", "submit"]), let flag = arguments.firstIndex(of: "--job-id") {
            submissions.append(arguments)
            let id = arguments[flag + 1]
            states[id] = "queued"
            return try JSONSerialization.data(withJSONObject: record(id))
        }
        if arguments == ["jobs", "list"] {
            return try JSONSerialization.data(withJSONObject: states.keys.map(record))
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
