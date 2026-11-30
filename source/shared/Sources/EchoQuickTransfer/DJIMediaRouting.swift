struct DJIMediaRouting {
    let localID: UInt32
    private(set) var peerID: UInt32?
    private var directedSequence: UInt32 = 0

    init(localID: UInt32) {
        self.localID = localID
    }

    mutating func observe(_ frame: DUMLFrame) -> Bool {
        guard frame.set == 0x51, frame.command == 1, frame.payload.count >= 35 else { return false }
        let innerLength = Int(DJIBytes.word(frame.payload, 1) & 0x3ff)
        guard innerLength >= 13, frame.payload.count == innerLength + 22,
            let inner = DUMLFrame.decode(Array(frame.payload.prefix(innerLength))),
            inner.sender == 0xe9, inner.receiver == 0xee
        else { return false }
        let tail = Array(frame.payload.dropFirst(innerLength))
        guard tail[4] == 2, tail[13] == 1 else { return false }
        let sender = DJIBytes.integer(tail, 0)
        let destination = DJIBytes.integer(tail, 9)
        guard sender != 0, sender != .max, destination == .max || destination == localID else { return false }
        guard peerID == nil else { return false }
        peerID = sender
        return true
    }

    mutating func trailer(broadcast: Bool) -> [UInt8] {
        // DJI Fly's broadcast beacons always carry 1. Directed messages have their own
        // sequence starting at 1; consuming it for a beacon leaves a gap at session-open.
        if !broadcast { directedSequence &+= 1 }
        let sequence: UInt32 = broadcast ? 1 : directedSequence
        // Broadcast our identity; address session messages to the endpoint announced by this drone.
        // The two four-byte endpoint IDs are session data, not constants from a reference capture.
        let destination: UInt32 = broadcast ? .max : (peerID ?? .max)
        return DJIBytes.littleEndian(localID) + [2] + DJIBytes.littleEndian(sequence)
            + DJIBytes.littleEndian(destination) + [1, broadcast ? 0x82 : 0xe2, 0, 0, 0, 0, 0, 0, 0]
    }
}
