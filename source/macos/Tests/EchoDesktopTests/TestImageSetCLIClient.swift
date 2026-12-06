import Foundation

@testable import EchoDesktop

final class TestImageSetCLIClient: CLIClient {
    var setName = "photos"
    var rejectRename = false
    var rejectRemoval = false
    var removed = false
    private(set) var removals: [[String]] = []
    private(set) var renames: [[String]] = []
    private let fixture = TestPipelineGroupCLIClient()

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        let command = Array(arguments.dropFirst(2))
        if command.prefix(2) == ["sets", "remove"] {
            removals.append(command)
            if rejectRemoval { throw CLIError(message: "The project is locked.") }
            removed = true
            return Data("{}".utf8)
        }
        if command.prefix(2) == ["sets", "rename"] {
            renames.append(command)
            if rejectRename { throw CLIError(message: "An image set with that name already exists.") }
            setName = command[4]
            return Data("{}".utf8)
        }
        let data = try await fixture.execute(arguments, progress: progress)
        guard command.first == "inspect" else { return data }
        var object = try JSONSerialization.jsonObject(with: data) as! [String: Any]
        var project = object["project"] as! [String: Any]
        project["images"] = (project["images"] as! [[String: Any]]).map { photo in
            var renamed = photo
            renamed["sets"] = removed ? [] : [setName]
            return renamed
        }
        object["project"] = project
        return try JSONSerialization.data(withJSONObject: object)
    }
}
