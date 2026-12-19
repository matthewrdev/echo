import Foundation

public struct HostCommandClient: Sendable {
    let executable: URL

    public init(executable: URL) { self.executable = executable }

    public func execute(_ arguments: [String]) async throws -> Data {
        try executeSynchronously(arguments)
    }

    func executeSynchronously(_ arguments: [String]) throws -> Data {
        let process = Process()
        process.executableURL = executable
        process.arguments = arguments
        process.standardInput = FileHandle.nullDevice
        let output = Pipe()
        process.standardOutput = output
        process.standardError = output
        try process.run()
        let data = try output.fileHandleForReading.readToEnd() ?? Data()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else {
            let message = String(decoding: data.prefix(500), as: UTF8.self)
            throw NSError(
                domain: "EchoHost", code: Int(process.terminationStatus),
                userInfo: [
                    NSLocalizedDescriptionKey: message.isEmpty ? "Echo command failed." : message
                ])
        }
        return data
    }
}
