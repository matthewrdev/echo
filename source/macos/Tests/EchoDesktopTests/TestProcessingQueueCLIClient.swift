import Foundation

@testable import EchoDesktop

final class TestProcessingQueueCLIClient: CLIClient {
    var revision = 1
    var completed: [String] = []
    var starts: [[String]] = []
    var fail = false
    var waitsForCancellation = false
    var activeRunID: String?
    var cancelled = false

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        let command = Array(arguments.dropFirst(2))
        if command == ["project", "info"] {
            return Data(
                "{\"id\":\"p\",\"name\":\"Project\",\"revision\":\(revision),\"images\":[],\"settings\":{},\"hints\":[]}"
                    .utf8)
        }
        if command == ["run", "list"] {
            return try JSONSerialization.data(
                withJSONObject: completed.map {
                    [
                        "id": $0, "status": $0 == activeRunID ? "running" : cancelled ? "cancelled" : "completed",
                        "target": "export", "created": "",
                    ]
                })
        }
        if command.prefix(2) == ["run", "start"] {
            starts.append(command)
            if fail { throw CLIError(message: "Test processing failure") }
            let id = UUID().uuidString
            completed.append(id)
            if waitsForCancellation {
                activeRunID = id
                while !cancelled { try await Task.sleep(for: .milliseconds(10)) }
                activeRunID = nil
            }
            return Data()
        }
        if command.prefix(2) == ["run", "cancel"], command.last == activeRunID {
            cancelled = true
            return Data()
        }
        throw CLIError(message: "Unexpected command: \(command)")
    }
}
