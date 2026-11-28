import Foundation

@testable import EchoQuickTransfer

@MainActor
final class ScriptedDJIDatagrams: QuickTransferDatagrams {
    var holdCatalogue = false
    private(set) var releases = 0
    private(set) var closed = true
    private var incoming: [[UInt8]] = []

    func open() async throws { closed = false }
    func close() {
        closed = true
        incoming = []
    }

    func drain() throws -> [[UInt8]] {
        let result = incoming
        incoming = []
        return result
    }

    func send(_ data: [UInt8]) throws {
        guard !closed else { throw QuickTransferError("Closed test connection") }
        let session = DJIBytes.word(data, 2)
        if data[6] == 0 {
            incoming.append(DJIDatagram.encode(type: 0, session: session, sequence: 0, payload: [0]))
            return
        }
        guard data[6] == 5 else { return }
        var parser = DUMLStream()
        for frame in parser.append(Array(data.dropFirst(20))) {
            if frame.set == 0x51, frame.command == 2 {
                enqueue(
                    DUMLFrame(
                        sender: 0xe9, receiver: 0xee, sequence: 123,
                        set: 0x51, command: 8, payload: [0, 0, 0x11] + Array("1234567890ABCDEFGHIJ".utf8) + [0]),
                    session: session)
            }
            if frame.set == 0x51, frame.command == 6, frame.flags == 0x40 {
                enqueue(
                    DUMLFrame(
                        sender: 0xe9, receiver: 0xee, sequence: 124,
                        set: 0x51, command: 6, payload: []), session: session)
            }
            guard frame.set == 0, frame.command == 0x26, frame.payload.count >= 10 else { continue }
            if frame.payload[1] == 4 { releases += 1 }
            guard frame.payload[1] == 0, !holdCatalogue else { continue }
            let url = Bundle.module.url(forResource: "mavic3_manifest", withExtension: "txt", subdirectory: "Fixtures")!
            let line = try String(contentsOf: url).split(separator: "\n").first { $0.hasPrefix("221 ") }!
            var payload = DJIBytes.hex(String(line.split(separator: " ")[2]))
            payload.replaceSubrange(4..<6, with: frame.payload[4..<6])
            enqueue(DUMLFrame(set: 0, command: 0x27, payload: payload), session: session, download: true)
        }
    }

    private func enqueue(_ frame: DUMLFrame, session: UInt16, download: Bool = false) {
        let routing = Array(repeating: UInt8(0), count: 12)
        incoming.append(
            DJIDatagram.encode(
                type: download ? 3 : 1, session: session, sequence: 0,
                payload: routing + frame.encoded()))
    }
}
