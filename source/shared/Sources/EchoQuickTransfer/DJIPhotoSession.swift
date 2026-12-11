import EchoDiagnostics
import Foundation

@MainActor
public final class DJIPhotoSession: QuickTransferPhotoSession {
    private let logger: any EchoLogging
    private let transport: QuickTransferDatagrams
    private let identity: String
    private let localRoutingID: UInt32?
    private var diagnostics: DJIProtocolDiagnostics
    private var openingStage = "transport"
    private var session: UInt16 = 0
    private var base: UInt16 = 0
    private var sequence: UInt16 = 0
    private var commandSequence: UInt16 = 0xa000
    private var commandCount: UInt8 = 0
    private var commandWindow = DJICommandWindow()
    private var mediaRouting = DJIMediaRouting(localID: 0)
    private var videoCursor: UInt16 = 0
    private var downloadCursor: UInt16 = 0
    private var peerCommandCursor: UInt16?
    private var videoWindowStart: UInt16 = 0
    private var pendingPackets: [[UInt8]] = []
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
    private var announcingIdentity = false
    private var lastIdentity = ContinuousClock.now
    private var lastAck = ContinuousClock.now
    private var active = false
    private var listing = false
    private var prefetchedPage: [QuickTransferPhoto]?
    public private(set) var hasMore = false

    public init(
        transport: QuickTransferDatagrams, identity: String, logger: any EchoLogging, localRoutingID: UInt32? = nil
    ) {
        self.logger = logger
        self.transport = transport
        self.identity = identity
        self.localRoutingID = localRoutingID
        diagnostics = DJIProtocolDiagnostics(logger: logger)
    }

    public func open() async throws {
        close()
        session = UInt16.random(in: 0x1000...0xfffe)
        base = UInt16.random(in: 0x1000...0xefff) & 0xfff8
        sequence = base
        mediaRouting = DJIMediaRouting(localID: localRoutingID ?? UInt32.random(in: 1..<UInt32.max))
        do {
            try await transport.open()
            logger.info("drone.handshake.started")
            openingStage = "transportHandshake"
            try await handshake()
            logger.info("drone.handshake.completed")
            try await prepareMediaTransport()
            logger.info("drone.mediaSession.started")
            hasMore = true
            try await openMediaSession()
            logger.info("drone.mediaSession.completed")
            active = true
            keepAlive = Task { [weak self] in
                while !Task.isCancelled {
                    do {
                        guard let self else { return }
                        try self.pump()
                        try await Task.sleep(for: .milliseconds(25))
                    } catch {
                        if !Task.isCancelled {
                            self?.logger.failure("drone.keepAlive", error: error)
                            self?.failure = error
                        }
                        return
                    }
                }
            }
        } catch {
            diagnostics.summarize(
                stage: openingStage, challengeReceived: challenge != nil, serialDecoded: serial != nil)
            logger.failure("drone.session.open", error: error)
            close()
            throw error
        }
    }

    public func nextPage() async throws -> [QuickTransferPhoto] {
        guard active else { return [] }
        if let failure { throw failure }
        if let prefetchedPage {
            self.prefetchedPage = nil
            return prefetchedPage
        }
        guard hasMore else { return [] }
        guard let page = try await readPage(timeout: .seconds(12)) else {
            throw QuickTransferError(
                "The drone did not return a complete photo catalogue. Mini 3 Pro support is experimental.")
        }
        return page
    }

    private func readPage(timeout: Duration) async throws -> [QuickTransferPhoto]? {
        guard !listing else { throw QuickTransferError("A photo catalogue request is already running.") }
        listing = true
        defer { listing = false }
        if let failure { throw failure }
        let query = querySequence
        querySequence &+= 1
        received.removeAll()
        var manifest = DJIManifest(sequence: query)
        logger.info("drone.catalogue.requested", fields: ["query": String(query)])
        try send(set: 0, command: 0x26, payload: DJIManifest.query(sequence: query, cursor: cursor))
        defer { try? send(set: 0, command: 0x26, payload: DJIManifest.release(sequence: query)) }
        let deadline = ContinuousClock.now + timeout
        var proceeded = false
        while !manifest.complete {
            try Task.checkCancellation()
            // Opening probes run before the background keep-alive starts.
            try pump()
            if let failure { throw failure }
            guard ContinuousClock.now < deadline else { return nil }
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
        logger.info(
            "drone.catalogue.decoded",
            fields: ["records": String(page.recordCount), "photos": String(page.photos.count)])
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
        prefetchedPage = nil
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
        commandWindow = DJICommandWindow()
        mediaRouting = DJIMediaRouting(localID: 0)
        videoCursor = 0
        downloadCursor = 0
        peerCommandCursor = nil
        videoWindowStart = 0
        pendingPackets = []
        identityCounter = 0
        announcingIdentity = false
        lastPacket = .now
        lastAck = .now
        lastIdentity = .now
        diagnostics = DJIProtocolDiagnostics(logger: logger)
        openingStage = "transport"
    }

    private func handshake() async throws {
        var payload = DJIBytes.hex("000064006400c005140000640000019001c005140000640014006400c00514000064000101040102")
        payload.replaceSubrange(0..<2, with: DJIBytes.littleEndian(base))
        for _ in 0..<20 {
            try Task.checkCancellation()
            // The command-window seed belongs in the body. DJI Fly's transport
            // handshake (including retries) always uses header sequence zero.
            try transport.send(DJIDatagram.encode(type: 0, session: session, sequence: 0, payload: payload))
            let deadline = ContinuousClock.now + .milliseconds(350)
            while ContinuousClock.now < deadline {
                let packets = try transport.drain()
                if packets.contains(where: { DJIDatagram.decode($0, session: session)?.type == 0 }) {
                    // A socket drain may contain the initial stream window as well as the handshake reply.
                    pendingPackets = packets.filter { DJIDatagram.decode($0, session: session)?.type != 0 }
                    lastPacket = .now
                    return
                }
                try await Task.sleep(for: .milliseconds(25))
            }
        }
        throw QuickTransferError("The drone's transfer service did not answer. Close DJI Fly and retry near the drone.")
    }

    private func prepareMediaTransport() async throws {
        openingStage = "transportWindow"
        // Let the peer advertise its window and acknowledge it before issuing media commands.
        try await pump(for: .seconds(2))
        guard let peerCommandCursor else {
            throw QuickTransferError(
                "The drone connected but did not establish its transfer window. Try connecting again.")
        }
        // Type 0x01 has independent video, download, and command windows. The video
        // start at packet offset 8 can already be thousands ahead of our command seed.
        sequence = peerCommandCursor &+ 8
        try acknowledge()
        logger.info(
            "drone.protocol.windowReady",
            fields: [
                "proposedBase": String(base), "peerCommandCursor": String(peerCommandCursor),
                "baseMatched": String(base == peerCommandCursor), "firstCommandSequence": String(sequence),
                "videoWindowStart": String(videoWindowStart),
                "videoCursor": String(videoCursor), "downloadCursor": String(downloadCursor),
            ])
    }

    private func pump(for duration: Duration) async throws {
        let deadline = ContinuousClock.now + duration
        while ContinuousClock.now < deadline {
            try pump()
            try await Task.sleep(for: .milliseconds(25))
        }
    }

    private func openMediaSession() async throws {
        openingStage = "mediaChallenge"
        // Fly announces the same software identity across BLE and Wi-Fi, then
        // registers the media client directly before opening the routed session.
        try commandPacket(
            DUMLFrame(
                receiver: 7, set: 7, command: 0x93,
                payload: DJIBluetoothHandshake.deviceInformation(identity: identity)))
        try commandPacket(
            DUMLFrame(
                sender: 0xee, receiver: 0xe9, set: 0x51, command: 0x34,
                payload: [0, 4, 2, 0, 0] + identityBytes + Array(repeating: 0, count: 14)))
        try sendIdentity()
        announcingIdentity = true
        try await pump(for: .milliseconds(400))
        var selectedProfile: DJIMediaProfile?
        for profile in DJIMediaProfile.allCases {
            for attempt in 1...2 {
                logger.info(
                    "drone.mediaSession.variant", fields: ["variant": profile.rawValue, "attempt": String(attempt)])
                try tunnel(command: 2, flags: 0x40, id: 0x10, payload: DJIBytes.hex(profile.rawValue))
                let deadline = ContinuousClock.now + .milliseconds(1500)
                while challenge == nil && ContinuousClock.now < deadline {
                    try pump()
                    try await Task.sleep(for: .milliseconds(25))
                }
                if challenge != nil { break }
            }
            diagnostics.summarize(
                stage: openingStage, challengeReceived: challenge != nil, serialDecoded: serial != nil)
            if challenge != nil {
                selectedProfile = profile
                break
            }
        }
        guard let challenge, let serial, let selectedProfile else {
            logCommandWindow()
            openingStage = "mediaCatalogueProbe"
            logger.info("drone.mediaSession.probingCatalogue")
            // Some firmware/session states may already serve media without issuing a new
            // challenge. A complete, validated catalogue is the only evidence we accept.
            if let page = try await readPage(timeout: .seconds(3)) {
                prefetchedPage = page
                logger.info("drone.mediaSession.catalogueAvailable", fields: ["photos": String(page.count)])
                return
            }
            logCommandWindow()
            throw QuickTransferError(
                "Connected to the drone, but Echo could not complete media negotiation. No photos were imported.")
        }
        openingStage = "mediaConfirmation"
        try tunnel(command: 8, flags: 0xc0, id: challenge.sequence, payload: serial.response)
        try await Task.sleep(for: .milliseconds(200))
        try tunnel(
            command: 6, flags: 0x40, id: 0x7d,
            payload: [4, 2, 0] + identityBytes + [0] + serial.response + selectedProfile.confirmationSuffix)
        let deadline = ContinuousClock.now + .seconds(4)
        while ContinuousClock.now < deadline {
            try Task.checkCancellation()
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

    private func logCommandWindow() {
        logger.info(
            "drone.protocol.commandWindow",
            fields: [
                "sentThrough": String(sequence &- 8),
                "acknowledgedThrough": peerCommandCursor.map(String.init) ?? "unavailable",
            ])
    }

    private func pump() throws {
        try Task.checkCancellation()
        let packets = pendingPackets + (try transport.drain())
        pendingPackets = []
        for packet in packets {
            guard let datagram = DJIDatagram.decode(packet, session: session) else {
                if !active {
                    diagnostics.rejected(
                        reason: DJIDatagram.rejectionReason(packet, session: session) ?? "unknown",
                        byteCount: packet.count)
                }
                continue
            }
            lastPacket = .now
            if datagram.type == 1, packet.count >= 34 {
                // The fixed window fields also prefix status packets carrying DUML telemetry.
                videoWindowStart = DJIBytes.word(packet, 8)
                videoCursor = DJIBytes.word(packet, 10)
                downloadCursor = DJIBytes.word(packet, 18)
                peerCommandCursor = DJIBytes.word(packet, 26)
                commandWindow.acknowledge(through: DJIBytes.word(packet, 26))
            }
            let frames: [DUMLFrame]
            if datagram.type == 3, datagram.payload.count > 12 {
                frames = stream.append(Array(datagram.payload.dropFirst(12)))
                if !active { diagnostics.received(datagram, frames: frames, scanner: stream) }
            } else {
                var scanner = DUMLStream()
                frames = scanner.append(datagram.payload)
                if !active { diagnostics.received(datagram, frames: frames, scanner: scanner) }
            }
            for frame in frames {
                if mediaRouting.observe(frame) {
                    logger.info("drone.mediaSession.endpointLearned")
                }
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
        let retries = commandWindow.retriesDue(at: .now)
        for packet in retries { try transport.send(packet) }
        if !retries.isEmpty {
            logger.info("drone.protocol.commandsRetried", fields: ["count": String(retries.count)])
        }
        if announcingIdentity, ContinuousClock.now - lastIdentity >= .milliseconds(200) {
            try sendIdentity()
        }
    }

    private func takeFrames() -> [DUMLFrame] {
        let result = received
        received.removeAll(keepingCapacity: true)
        return result
    }

    private func sendIdentity() throws {
        identityCounter &+= 1
        var payload = DJIBytes.hex("05040200") + identityBytes
        payload += DJIBytes.hex("000101010000000000000100000101018d01000084dc22000000e00c00000000")
        payload.replaceSubrange(39..<43, with: DJIBytes.littleEndian(identityCounter))
        payload.replaceSubrange(43..<47, with: DJIBytes.littleEndian(identityCounter &* 500))
        try tunnel(command: 0x13, flags: 0, id: 0x7c, payload: payload)
        lastIdentity = .now
    }

    private var identityBytes: [UInt8] {
        // The wire field is 19 bytes. Shortening it shifts the fixed counter and uptime offsets.
        let bytes = Array(identity.utf8.prefix(19))
        return bytes + Array(repeating: 0, count: 19 - bytes.count)
    }

    private func tunnel(command: UInt8, flags: UInt8, id: UInt16, payload: [UInt8]) throws {
        let inner = DUMLFrame(
            sender: 0xee, receiver: 0xe9, sequence: id,
            flags: flags, set: 0x51, command: command, payload: payload
        ).encoded()
        let trailer = mediaRouting.trailer(broadcast: command == 0x13)
        // Identity broadcasts have their own counter; the envelope must match the routing trailer.
        try commandPacket(
            DUMLFrame(
                sender: 0x3b, receiver: 0xe9, sequence: DJIBytes.word(trailer, 5),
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
            + [0, 0, 0, 0, commandCount, 1, 0, 0]
        let packet = DJIDatagram.encode(
            type: 5, session: session, sequence: sequence, payload: routing + frame.encoded())
        try commandWindow.enqueue(sequence: sequence, bytes: packet, now: .now)
        try transport.send(packet)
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
