import Foundation

@testable import EchoDesktop

actor TestNewProjectCLIClient: CLIClient {
    private let photos = TestPhotoFolderCLIClient()
    private(set) var requests: [[String]] = []
    private let failingCommand: String?

    init(failingCommand: String? = nil) {
        self.failingCommand = failingCommand
    }

    func execute(_ arguments: [String], progress: @escaping @Sendable (String) -> Void) async throws -> Data {
        requests.append(arguments)
        if arguments.contains(failingCommand ?? "never") { throw CLIError(message: "Creation test failure") }
        if arguments.prefix(2) == ["project", "init"] { return Data("{}".utf8) }
        return try await photos.execute(arguments, progress: progress)
    }
}
