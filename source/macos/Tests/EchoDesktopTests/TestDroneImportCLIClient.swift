import Foundation

@testable import EchoDesktop

final class TestDroneImportCLIClient: CLIClient {
    private let fixture = TestPipelineGroupCLIClient()
    private(set) var imports: [String] = []
    private(set) var entries: [[String: String]] = []
    private(set) var manifest: URL?
    var rejectImport = false

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        guard arguments.count == 6, arguments[2...4] == ["images", "import", "--manifest"] else {
            return try await fixture.execute(arguments, progress: progress)
        }
        imports.append(arguments[1])
        let url = URL(fileURLWithPath: arguments[5])
        manifest = url
        entries = try JSONDecoder().decode([[String: String]].self, from: Data(contentsOf: url))
        if rejectImport { throw CLIError(message: "Project locked") }
        return Data(#"{"imported":[{"id":"new","hash":"abc"}]}"#.utf8)
    }
}
