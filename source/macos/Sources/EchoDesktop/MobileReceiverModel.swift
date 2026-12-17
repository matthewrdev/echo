import Foundation
import SwiftUI

@MainActor
final class MobileReceiverModel: ObservableObject {
    private let executable: URL
    private var process: Process?
    private var input: Pipe?
    @Published private(set) var pairing: MobileReceiverPairing?
    @Published private(set) var progress: MobileReceiverProgress?
    @Published private(set) var error: String?
    @Published private(set) var running = false

    init(executable: URL) { self.executable = executable }

    func start(project: String) {
        guard process == nil else { return }
        error = nil
        pairing = nil
        progress = nil
        let child = Process()
        child.executableURL = executable
        child.arguments = ["--project", project, "mobile", "receive", "--stdio", "--events", "ndjson"]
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
                    let data = Data(line.utf8)
                    let decoder = JSONDecoder()
                    if let update = try? decoder.decode(MobileReceiverProgress.self, from: data) {
                        Task { @MainActor in
                            guard let self, self.process === child, self.input != nil,
                                update.sequence > (self.progress?.sequence ?? 0)
                            else { return }
                            self.progress = update
                        }
                    } else if let record = try? decoder.decode(MobileReceiverPairing.self, from: data) {
                        Task { @MainActor in
                            guard let self, self.process === child, self.input != nil else { return }
                            self.pairing = record
                        }
                    }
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
                    self.progress = nil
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
        progress = nil
    }
}
