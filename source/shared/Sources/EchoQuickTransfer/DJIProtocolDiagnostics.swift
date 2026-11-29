import EchoDiagnostics
import Foundation

struct DJIProtocolDiagnostics {
    private let logger: any EchoLogging
    private var packetShapes: Set<String> = []
    private var frameShapes: Set<String> = []
    private var rejectionReasons: Set<String> = []
    private var packets = 0
    private var rejectedPackets = 0
    private var frames = 0
    private var invalidFrameChecksums = 0
    private var incompleteFramePackets = 0
    private var types: [UInt8: Int] = [:]

    init(logger: any EchoLogging) {
        self.logger = logger
    }

    mutating func rejected(reason: String, byteCount: Int) {
        rejectedPackets += 1
        if rejectionReasons.insert(reason).inserted {
            logger.info("drone.protocol.datagramRejected", fields: ["reason": reason, "bytes": String(byteCount)])
        }
    }

    mutating func received(_ datagram: DJIDatagram, frames decoded: [DUMLFrame], scanner: DUMLStream) {
        packets += 1
        frames += decoded.count
        types[datagram.type, default: 0] += 1
        invalidFrameChecksums += scanner.invalidChecksums
        if scanner.bufferedByteCount >= 4 { incompleteFramePackets += 1 }
        // Record only protocol metadata, never credentials, serial numbers, identities, or media payloads.
        let packetShape = "\(datagram.type):\(datagram.payload.count)"
        if packetShapes.count < 12, packetShapes.insert(packetShape).inserted {
            logger.info(
                "drone.protocol.datagram",
                fields: [
                    "type": String(datagram.type), "payloadBytes": String(datagram.payload.count),
                    "frames": String(decoded.count), "bufferedBytes": String(scanner.bufferedByteCount),
                    "invalidChecksums": String(scanner.invalidChecksums),
                ])
        }
        for frame in decoded {
            let shape = "\(frame.sender):\(frame.receiver):\(frame.set):\(frame.command):\(frame.flags)"
            if frameShapes.count < 24, frameShapes.insert(shape).inserted {
                logger.info(
                    "drone.protocol.frame",
                    fields: [
                        "sender": String(frame.sender), "receiver": String(frame.receiver),
                        "set": String(frame.set), "command": String(frame.command), "flags": String(frame.flags),
                        "payloadBytes": String(frame.payload.count),
                    ])
            }
        }
    }

    func summarize(stage: String, challengeReceived: Bool, serialDecoded: Bool) {
        logger.info(
            "drone.protocol.summary",
            fields: [
                "stage": stage, "datagrams": String(packets), "rejectedDatagrams": String(rejectedPackets),
                "frames": String(frames), "invalidChecksums": String(invalidFrameChecksums),
                "incompleteFramePackets": String(incompleteFramePackets),
                "datagramTypes": types.keys.sorted().map { "\($0):\(types[$0]!)" }.joined(separator: ","),
                "challengeReceived": String(challengeReceived), "serialDecoded": String(serialDecoded),
            ])
    }
}
