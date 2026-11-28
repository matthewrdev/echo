import Foundation

final class MobileReceiverOutputReader {
    private let handle: FileHandle

    init(handle: FileHandle) { self.handle = handle }

    func read(_ onLine: @Sendable (String) -> Void) {
        var pending = Data()
        while true {
            // The receiver stays alive after emitting its pairing record. Read the
            // available bytes rather than waiting for a filled buffer or EOF.
            let chunk = handle.availableData
            guard !chunk.isEmpty else { return }
            pending.append(chunk)
            while let newline = pending.firstIndex(of: 10) {
                onLine(String(decoding: pending[..<newline], as: UTF8.self))
                pending.removeSubrange(...newline)
            }
        }
    }
}
