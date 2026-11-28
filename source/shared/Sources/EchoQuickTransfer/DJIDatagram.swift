import Foundation

struct DJIDatagram {
    let type: UInt8
    let sequence: UInt16
    let payload: [UInt8]

    static func encode(type: UInt8, session: UInt16, sequence: UInt16, payload: [UInt8]) -> [UInt8] {
        precondition(payload.count < 16376)
        var header =
            DJIBytes.littleEndian(UInt16(payload.count + 8) | 0x8000)
            + DJIBytes.littleEndian(session) + DJIBytes.littleEndian(sequence) + [type]
        header.append(header.reduce(0, ^))
        return header + payload
    }

    static func decode(_ bytes: [UInt8], session: UInt16) -> DJIDatagram? {
        guard bytes.count >= 8,
            DJIBytes.word(bytes, 0) & 0x3fff == bytes.count,
            bytes[1] & 0x80 != 0, DJIBytes.word(bytes, 2) == session,
            bytes.prefix(7).reduce(0, ^) == bytes[7]
        else { return nil }
        return DJIDatagram(type: bytes[6], sequence: DJIBytes.word(bytes, 4), payload: Array(bytes.dropFirst(8)))
    }
}
