import Foundation

@testable import EchoDesktop

@MainActor
enum TestWorkspaceQueue {
    static func make(cli: CLIClient) -> ProcessingQueue {
        let root = URL.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        return ProcessingQueue(
            client: CLIProjectClient(cli: cli), store: FileProcessingQueueStore(root: root, files: .default),
            processInfo: .processInfo, host: DesktopProcessingHost(cli: cli, readJobs: { [] }))
    }
}
