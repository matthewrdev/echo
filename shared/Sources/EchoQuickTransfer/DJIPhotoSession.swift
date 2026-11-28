import Foundation

@MainActor
public final class DJIPhotoSession: QuickTransferPhotoSession {
    private let transport: QuickTransferDatagrams
    private let identity: String
    private var session: UInt16 = 0
    private var base: UInt16 = 0
    private var sequence: UInt16 = 0
    private var commandSequence: UInt16 = 0xa000
    private var commandCount: UInt8 = 0
    private var tunnelSequence: UInt16 = 0
    private var videoCursor: UInt16 = 0
    private var downloadCursor: UInt16 = 0
    private var stream = DUMLStream()
    private var received: [DUMLFrame] = []
    private var serial: DJISerial?
    private var challenge: DUMLFrame?
    private var querySequence: UInt16 = 12
    private var cursor: UInt32 = 1
    private var seen: Set<UInt32> = []
    private var keepAlive: Task<Void, Never>?
    private var failure: Error?
    private var lastPacket = ContinuousClock.now
    private var identityCounter: UInt32 = 0
    private var lastIdentity = ContinuousClock.now
    private var lastAck = ContinuousClock.now
    private var active = false
    private var listing = false
    public private(set) var hasMore = false

    public init(transport: QuickTransferDatagrams, identity: String) {
        self.transport = transport
        self.identity = identity
    }

    public func open() async throws {
        close()
        session = UInt16.random(in: 0x1000...0xfffe)
        base = UInt16.random(in: 0x1000...0xefff) & 0xfff8
        sequence = base
        do {
            try await transport.open()
            try await handshake()
            try await openMediaSession()
            active = true
            hasMore = true
            keepAlive = Task { [weak self] in
                while !Task.isCancelled {
                    do {
                        guard let self else { return }
                        try self.pump()
                        try await Task.sleep(for: .milliseconds(25))
                    } catch {
                        if !Task.isCancelled { self?.failure = error }
                        return
                    }
                }
            }
        } catch {
            close()
            throw error
        }
    }

    public func nextPage() async throws -> [QuickTransferPhoto] {
        guard active, hasMore else { return [] }
        guard !listing else { throw QuickTransferError("A photo catalogue request is already running.") }
        listing = true
        defer { listing = false }
        if let failure { throw failure }
        let query = querySequence
        querySequence &+= 1
        received.removeAll()
        var manifest = DJIManifest(sequence: query)
        try send(set: 0, command: 0x26, payload: DJIManifest.query(sequence: query, cursor: cursor))
        defer { try? send(set: 0, command: 0x26, payload: DJIManifest.release(sequence: query)) }
        let deadline = ContinuousClock.now + .seconds(12)
        var proceeded = false
        while !manifest.complete {
            try Task.checkCancellation()
            if let failure { throw failure }
            guard ContinuousClock.now < deadline else {
                throw QuickTransferError(
                    "The drone did not return a complete photo catalogue. Mini 3 Pro support is experimental.")
            }
            for frame in takeFrames() where frame.set == 0 && frame.command == 0x27 {
                let payload = frame.payload
                guard payload.count >= 10, payload[0] == 0x4a,
                    DJIBytes.word(payload, 4) == query
                else { continue }
                if payload[1] == 3, !proceeded {
                    try send(set: 0, command: 0x26, payload: DJIManifest.proceed(sequence: query))
                    proceeded = true
                }
                try manifest.accept(payload)
            }
            if !manifest.complete { try await Task.sleep(for: .milliseconds(25)) }
        }
        let page = try manifest.decode()
        let fresh = page.photos.filter { seen.insert($0.id).inserted }
        if let oldest = page.oldestIndex, cursor == 1 || oldest < cursor {
            cursor = oldest
        } else {
            hasMore = false
        }
        if page.recordCount == 0 { hasMore = false }
        return fresh
    }

    public func checkConnection() throws {
        if let failure { throw failure }
        guard active else { throw QuickTransferError("Reconnect to the drone before downloading photos.") }
    }

    public func close() {
        keepAlive?.cancel()
        keepAlive = nil
        transport.close()
        active = false
        listing = false
        hasMore = false
        failure = nil
        received = []
        stream = DUMLStream()
        serial = nil
        challenge = nil
        seen = []
        cursor = 1
        commandSequence = 0xa000
        commandCount = 0
        tunnelSequence = 0
        videoCursor = 0
        downloadCursor = 0
        identityCounter = 0
        lastPacket = .now
        lastAck = .now
        lastIdentity = .now
    }

    private func handshake() async throws {
        var payload = DJIBytes.hex("000064006400c005140000640000019001c005140000640014006400c00514000064000101040102")
        payload.replaceSubrange(0..<2, with: DJIBytes.littleEndian(base))
        for _ in 0..<20 {
            try Task.checkCancellation()
            try raw(type: 0, payload: payload)
            let deadline = ContinuousClock.now + .milliseconds(350)
            while ContinuousClock.now < deadline {
                for packet in try transport.drain() {
                    if let datagram = DJIDatagram.decode(packet, session: session), datagram.type == 0 {
                        lastPacket = .now
                        sequence = base &+ 8
                        return
                    }
                }
                try await Task.sleep(for: .milliseconds(25))
            }
        }
        throw QuickTransferError("The drone's transfer service did not answer. Close DJI Fly and retry near the drone.")
    }

    private func openMediaSession() async throws {
        try sendIdentity()
        // Both variants are observed media-session opens. Mini 3 Pro still needs hardware verification.
        for variant in ["05ff040200", "0501040100"] {
            try tunnel(command: 2, flags: 0x40, id: 0x7c, payload: DJIBytes.hex(variant))
            let deadline = ContinuousClock.now + .seconds(3)
            while challenge == nil && ContinuousClock.now < deadline {
                try pump()
                try await Task.sleep(for: .milliseconds(25))
            }
            if challenge != nil { break }
        }
        guard let challenge, let serial else {
            throw QuickTransferError(
                "Pairing succeeded, but this drone did not accept Echo's experimental media handshake.")
        }
        try tunnel(command: 8, flags: 0xc0, id: challenge.sequence, payload: serial.response)
        try await Task.sleep(for: .milliseconds(200))
        try tunnel(
            command: 6, flags: 0x40, id: 0x7d,
            payload: [4, 2, 0] + Array(identity.prefix(17).utf8) + [0] + serial.response)
        let deadline = ContinuousClock.now + .seconds(4)
        while ContinuousClock.now < deadline {
            try pump()
            for frame in takeFrames() where frame.set == 0x51 && frame.command == 6 {
                if frame.flags & 0xc0 == 0x40 {
                    try tunnel(command: 6, flags: 0xc0, id: frame.sequence, payload: serial.response)
                    return
                }
            }
            try await Task.sleep(for: .milliseconds(25))
        }
        throw QuickTransferError("The drone did not finish its media handshake. No photos were imported.")
    }

    private func pump() throws {
        try Task.checkCancellation()
        for packet in try transport.drain() {
            guard let datagram = DJIDatagram.decode(packet, session: session) else { continue }
            lastPacket = .now
            if datagram.type == 1, packet.count == 34 {
                videoCursor = DJIBytes.word(packet, 10)
                downloadCursor = DJIBytes.word(packet, 18)
            }
            let frames: [DUMLFrame]
            if datagram.type == 3, datagram.payload.count > 12 {
                frames = stream.append(Array(datagram.payload.dropFirst(12)))
            } else {
                var scanner = DUMLStream()
                frames = scanner.append(datagram.payload)
            }
            for frame in frames {
                if frame.set == 0x51, frame.command == 8, frame.flags & 0xc0 == 0x40 {
                    challenge = frame
                    serial = DJISerial.read(frame.payload)
                }
                let openingSession = !active && frame.set == 0x51
                let catalogueReply = listing && frame.set == 0 && frame.command == 0x27
                if openingSession || catalogueReply {
                    received.append(frame)
                }
            }
        }
        guard received.count < 2048 else { throw QuickTransferError("Unexpected drone response volume. Reconnect.") }
        guard ContinuousClock.now - lastPacket < .seconds(10) else {
            throw QuickTransferError("The drone disconnected. Photos already imported remain in Echo.")
        }
        if ContinuousClock.now - lastAck >= .milliseconds(30) {
            try acknowledge()
            lastAck = .now
        }
        if ContinuousClock.now - lastIdentity >= .milliseconds(500) {
            try sendIdentity()
            lastIdentity = .now
        }
    }

    private func takeFrames() -> [DUMLFrame] {
        let result = received
        received.removeAll(keepingCapacity: true)
        return result
    }

    private func sendIdentity() throws {
        identityCounter &+= 1
        var payload = DJIBytes.hex("00040200") + Array(identity.prefix(17).utf8)
        payload += DJIBytes.hex("000401040000000000000100000101018d01000084dc22000000e00c00000000")
        payload.replaceSubrange(39..<43, with: DJIBytes.littleEndian(identityCounter))
        payload.replaceSubrange(43..<47, with: DJIBytes.littleEndian(identityCounter &* 500))
        try tunnel(command: 0x13, flags: 0, id: 0x7c, payload: payload)
    }

    private func tunnel(command: UInt8, flags: UInt8, id: UInt16, payload: [UInt8]) throws {
        tunnelSequence &+= 1
        let inner = DUMLFrame(
            sender: 0xee, receiver: 0xe9, sequence: id,
            flags: flags, set: 0x51, command: command, payload: payload
        ).encoded()
        var trailer = DJIBytes.hex("39fdb2ae020100000079102e9b010000000000000000")
        trailer[5] = UInt8(truncatingIfNeeded: tunnelSequence)
        try commandPacket(
            DUMLFrame(
                sender: 0x3b, receiver: 0xe9, sequence: tunnelSequence,
                flags: 0, set: 0x51, command: 1, payload: inner + trailer))
    }

    private func send(set: UInt8, command: UInt8, payload: [UInt8]) throws {
        commandSequence &+= 1
        try commandPacket(DUMLFrame(sequence: commandSequence, set: set, command: command, payload: payload))
    }

    private func commandPacket(_ frame: DUMLFrame) throws {
        commandCount &+= 1
        let routing =
            DJIBytes.littleEndian(sequence &- 8) + DJIBytes.littleEndian(sequence)
            + [0, 0, 0, 0, commandCount, 1, 0x60, 0]
        try raw(type: 5, payload: routing + frame.encoded())
    }

    private func raw(type: UInt8, payload: [UInt8]) throws {
        try transport.send(DJIDatagram.encode(type: type, session: session, sequence: sequence, payload: payload))
        sequence &+= 8
    }

    private func acknowledge() throws {
        var payload: [UInt8] = []
        for cursor in [videoCursor, downloadCursor, base] {
            payload += DJIBytes.littleEndian(cursor) + DJIBytes.littleEndian(cursor) + [0, 0, 0, 0]
        }
        try transport.send(DJIDatagram.encode(type: 4, session: session, sequence: 0, payload: payload + [0, 0]))
    }
}
