import Foundation
import SwiftUI

@MainActor
final class MobileReceiverModel: ObservableObject {
    private let executable: URL
    private var process: Process?
    private var input: Pipe?
    @Published private(set) var pairing: MobileReceiverPairing?
    @Published private(set) var error: String?
    @Published private(set) var running = false

    init(executable: URL) { self.executable = executable }

    func start(project: String) {
        guard process == nil else { return }
        error = nil
        pairing = nil
        let child = Process()
        child.executableURL = executable
        child.arguments = ["--project", project, "mobile", "receive", "--stdio"]
        let input = Pipe()
        let output = Pipe()
        let errors = Pipe()
        child.standardInput = input
        child.standardOutput = output
        child.standardError = errors
        do {
            try child.run()
            self.input = input
            process = child
            running = true
            DispatchQueue.global(qos: .utility).async { [weak self] in
                let messages = MobileReceiverOutputReader(handle: output.fileHandleForReading)
                messages.read { [weak self] line in
                    guard let record = try? JSONDecoder().decode(MobileReceiverPairing.self, from: Data(line.utf8))
                    else { return }
                    Task { @MainActor in self?.pairing = record }
                }
            }
            DispatchQueue.global(qos: .utility).async { [weak self] in
                let diagnostics = PipeCapture(handle: errors.fileHandleForReading, progress: nil)
                diagnostics.readToEnd()
                child.waitUntilExit()
                let detail = String(decoding: diagnostics.data, as: UTF8.self)
                Task { @MainActor in
                    guard let self else { return }
                    self.running = false
                    self.pairing = nil
                    self.process = nil
                    self.input = nil
                    if child.terminationStatus != 0 {
                        self.error = detail
                    }
                }
            }
        } catch { self.error = error.localizedDescription }
    }

    func stop() {
        try? input?.fileHandleForWriting.close()
        input = nil
        pairing = nil
    }
}
