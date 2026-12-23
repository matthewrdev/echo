import Foundation

@testable import EchoDesktop

final class TestProjectManagementCLIClient: CLIClient {
    private(set) var requests: [[String]] = []
    var renameDestination: String?
    var renameFailure: String?
    let response = Data(
        #"{"id":"saved-project","name":"Saved project","revision":1,"images":[],"settings":{},"hints":[],"catalog":\#(ProjectFixture.catalogJSON)}"#
            .utf8)

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        requests.append(arguments)
        if arguments.count == 6, arguments.suffix(4) == ["project", "delete", "--confirm", "saved-project"] {
            return Data()
        }
        let projectMutation = arguments.count >= 6 && arguments[2] == "project"
        if projectMutation, ["rename", "clone"].contains(arguments[3]) {
            if let renameFailure { throw CLIError(message: renameFailure) }
            var project = try JSONSerialization.jsonObject(with: response) as! [String: Any]
            project["name"] = arguments[5]
            if arguments[3] == "clone" { project["id"] = "copied-project" }
            return try JSONSerialization.data(withJSONObject: [
                "project": renameDestination ?? arguments[1], "data": project,
            ])
        }
        guard arguments.count == 4, arguments.suffix(2) == ["project", "info"] else {
            throw CLIError(message: "Saved artifacts cannot be read")
        }
        return response
    }
}
