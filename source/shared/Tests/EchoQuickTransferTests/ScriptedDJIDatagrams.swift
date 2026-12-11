import Foundation

@testable import EchoQuickTransfer

@MainActor
final class ScriptedDJIDatagrams: QuickTransferDatagrams {
    var holdCatalogue = false
    var peerVideoWindowOffset: UInt16 = 0
    var heartbeatIncludesTelemetry = false
    var requireAcknowledgedWindow = false
    var dropFirstOpenRequest = false
    var ignoreOpenRequests = false
    var catalogueAvailableWithoutHandshake = false
    var requiredOpenPayload: [UInt8]?
    var requiredConfirmationLength: Int?
    var requireZeroHandshakeSequence = false
    var dropCommandPackets = 0
    private(set) var droppedCommands: [[UInt8]] = []
    private(set) var acceptedCommands: [[UInt8]] = []
    private var mediaAuthorized = false
    private var clientRoutingID: UInt32?
    private var directedSequence: UInt32 = 0
    private let peerRoutingID: UInt32 = 0x5566_7788
    private(set) var firstCommandSequence: UInt16?
    private(set) var windowAcknowledged = false
    private(set) var openRequests = 0
    private(set) var commandBase: UInt16 = 0
    private var acceptedCommand: UInt16 = 0
    private var videoStart: UInt16 = 0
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
        mediaAuthorized = false
        clientRoutingID = nil
        directedSequence = 0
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
            if requireZeroHandshakeSequence, DJIBytes.word(data, 4) != 0 { return }
            commandBase = DJIBytes.word(data, 8)
            acceptedCommand = commandBase
            videoStart = commandBase &+ peerVideoWindowOffset
            let telemetry =
                heartbeatIncludesTelemetry ? DUMLFrame(set: 4, command: 0x1c, payload: [0x38]).encoded() : []
            // Deliberately put the heartbeat in the same drain as the handshake reply.
            incoming.append(DJIDatagram.encode(type: 1, session: session, sequence: 0, payload: status(telemetry)))
            enqueue(
                DUMLFrame(sender: 0xe9, receiver: 0xee, flags: 0, set: 0x51, command: 0x13, payload: [0]),
                session: session)
            incoming.append(DJIDatagram.encode(type: 0, session: session, sequence: 0, payload: [0]))
            return
        }
        if data[6] == 4 {
            windowAcknowledged =
                DJIBytes.word(data, 8) == videoStart &+ 56
                && DJIBytes.word(data, 16) == commandBase
            return
        }
        guard data[6] == 5 else { return }
        if firstCommandSequence == nil { firstCommandSequence = DJIBytes.word(data, 4) }
        if dropCommandPackets > 0 {
            dropCommandPackets -= 1
            droppedCommands.append(data)
            return
        }
        if requireAcknowledgedWindow {
            guard windowAcknowledged, DJIBytes.word(data, 4) == acceptedCommand &+ 8 else { return }
        }
        acceptedCommand = DJIBytes.word(data, 4)
        acceptedCommands.append(data)
        incoming.append(DJIDatagram.encode(type: 1, session: session, sequence: 0, payload: status([])))
        if let outer = DUMLFrame.decode(Array(data.dropFirst(20))), outer.set == 0x51, outer.command == 1 {
            let length = Int(DJIBytes.word(outer.payload, 1) & 0x3ff)
            guard outer.payload.count == length + 22 else { return }
            let tail = Array(outer.payload.dropFirst(length))
            // DJI Fly repeats the routing sequence in the outer DUML envelope.
            guard outer.sequence == DJIBytes.word(tail, 5) else { return }
            let sender = DJIBytes.integer(tail, 0)
            let destination = DJIBytes.integer(tail, 9)
            if outer.payload[10] == 0x13 {
                guard destination == .max, DJIBytes.integer(tail, 5) == 1 else { return }
                clientRoutingID = sender
            } else {
                guard sender == clientRoutingID, destination == peerRoutingID else { return }
                guard DJIBytes.integer(tail, 5) == directedSequence &+ 1 else { return }
                directedSequence &+= 1
            }
        }
        var parser = DUMLStream()
        for frame in parser.append(Array(data.dropFirst(20))) {
            if frame.set == 0x51, frame.command == 0x13 {
                identityPayloads.append(frame.payload)
            }
            if frame.set == 0x51, frame.command == 2 {
                openRequests += 1
                if ignoreOpenRequests { continue }
                if let requiredOpenPayload, frame.payload != requiredOpenPayload { continue }
                if dropFirstOpenRequest, openRequests == 1 { continue }
                enqueue(
                    DUMLFrame(
                        sender: 0xe9, receiver: 0xee, sequence: 123,
                        set: 0x51, command: 8, payload: [0, 0, 0x11] + Array("1234567890ABCDEFGHIJ".utf8) + [0]),
                    session: session)
            }
            if frame.set == 0x51, frame.command == 6, frame.flags == 0x40 {
                if let requiredConfirmationLength, frame.payload.count != requiredConfirmationLength { continue }
                confirmationPayloads.append(frame.payload)
                enqueue(
                    DUMLFrame(
                        sender: 0xe9, receiver: 0xee, sequence: 124,
                        set: 0x51, command: 6, payload: []), session: session)
            }
            if frame.set == 0x51, frame.command == 6, frame.flags == 0xc0 { mediaAuthorized = true }
            guard frame.set == 0, frame.command == 0x26, frame.payload.count >= 10 else { continue }
            if frame.payload[1] == 4 { releases += 1 }
            guard frame.payload[1] == 0, !holdCatalogue else { continue }
            guard mediaAuthorized || catalogueAvailableWithoutHandshake else { continue }
            let url = Bundle.module.url(forResource: "mavic3_manifest", withExtension: "txt", subdirectory: "Fixtures")!
            let line = try String(contentsOf: url).split(separator: "\n").first { $0.hasPrefix("221 ") }!
            var payload = DJIBytes.hex(String(line.split(separator: " ")[2]))
            payload.replaceSubrange(4..<6, with: frame.payload[4..<6])
            enqueue(DUMLFrame(set: 0, command: 0x27, payload: payload), session: session, download: true)
        }
    }

    private func enqueue(_ frame: DUMLFrame, session: UInt16, download: Bool = false) {
        let routing = Array(repeating: UInt8(0), count: 12)
        var bytes = frame.encoded()
        if frame.set == 0x51 {
            // Captured 22-byte envelope shape, with synthetic endpoint IDs.
            var tail = DJIBytes.hex("887766550202000000ffffffff01e200000000000000")
            tail.replaceSubrange(9..<13, with: DJIBytes.littleEndian(clientRoutingID ?? .max))
            bytes = DUMLFrame(sender: 0x27, receiver: 0xee, flags: 0, set: 0x51, command: 1, payload: bytes + tail)
                .encoded()
        }
        incoming.append(
            DJIDatagram.encode(
                type: download ? 3 : 1, session: session, sequence: 0,
                payload: download ? routing + bytes : status(bytes)))
    }

    private func status(_ telemetry: [UInt8]) -> [UInt8] {
        // Independent video/download send windows and the command receive window, then DUML length.
        var payload = Array(repeating: UInt8(0), count: 26)
        payload.replaceSubrange(0..<2, with: DJIBytes.littleEndian(videoStart))
        payload.replaceSubrange(2..<4, with: DJIBytes.littleEndian(videoStart &+ 56))
        payload.replaceSubrange(8..<10, with: DJIBytes.littleEndian(commandBase))
        payload.replaceSubrange(10..<12, with: DJIBytes.littleEndian(commandBase))
        payload.replaceSubrange(16..<18, with: DJIBytes.littleEndian(acceptedCommand))
        payload.replaceSubrange(18..<20, with: DJIBytes.littleEndian(acceptedCommand))
        payload.replaceSubrange(24..<26, with: DJIBytes.littleEndian(UInt16(telemetry.count)))
        return payload + telemetry
    }
}
