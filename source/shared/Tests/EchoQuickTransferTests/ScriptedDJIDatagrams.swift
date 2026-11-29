import Foundation

@testable import EchoQuickTransfer

@MainActor
final class ScriptedDJIDatagrams: QuickTransferDatagrams {
    var holdCatalogue = false
    var peerChannelOffset: UInt16 = 0
    var requireAcknowledgedWindow = false
    var dropFirstOpenRequest = false
    private(set) var firstCommandSequence: UInt16?
    private(set) var windowAcknowledged = false
    private(set) var openRequests = 0
    private var advertisedChannel: UInt16 = 0
    private(set) var releases = 0
    private(set) var closed = true
    private(set) var identityPayloads: [[UInt8]] = []
    private(set) var confirmationPayloads: [[UInt8]] = []
    private var incoming: [[UInt8]] = []

    func open() async throws {
        closed = false
        firstCommandSequence = nil
        windowAcknowledged = false
        openRequests = 0
    }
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
            advertisedChannel = DJIBytes.word(data, 8) &+ peerChannelOffset
            var window = Array(repeating: UInt8(0), count: 26)
            window.replaceSubrange(0..<2, with: DJIBytes.littleEndian(advertisedChannel))
            window.replaceSubrange(2..<4, with: DJIBytes.littleEndian(advertisedChannel &+ 16))
            window.replaceSubrange(10..<12, with: DJIBytes.littleEndian(advertisedChannel &+ 24))
            // Deliberately put the heartbeat in the same drain as the handshake reply.
            incoming.append(DJIDatagram.encode(type: 1, session: session, sequence: 0, payload: window))
            incoming.append(DJIDatagram.encode(type: 0, session: session, sequence: 0, payload: [0]))
            return
        }
        if data[6] == 4 {
            windowAcknowledged =
                DJIBytes.word(data, 8) == advertisedChannel &+ 16
                && DJIBytes.word(data, 16) == advertisedChannel &+ 24
            return
        }
        guard data[6] == 5 else { return }
        if firstCommandSequence == nil { firstCommandSequence = DJIBytes.word(data, 4) }
        if requireAcknowledgedWindow {
            guard windowAcknowledged, firstCommandSequence == advertisedChannel &+ 8 else { return }
        }
        var parser = DUMLStream()
        for frame in parser.append(Array(data.dropFirst(20))) {
            if frame.set == 0x51, frame.command == 0x13 {
                identityPayloads.append(frame.payload)
            }
            if frame.set == 0x51, frame.command == 2 {
                openRequests += 1
                if dropFirstOpenRequest, openRequests == 1 { continue }
                enqueue(
                    DUMLFrame(
                        sender: 0xe9, receiver: 0xee, sequence: 123,
                        set: 0x51, command: 8, payload: [0, 0, 0x11] + Array("1234567890ABCDEFGHIJ".utf8) + [0]),
                    session: session)
            }
            if frame.set == 0x51, frame.command == 6, frame.flags == 0x40 {
                confirmationPayloads.append(frame.payload)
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
