import Foundation

struct DUMLFrame: Equatable {
    let sender: UInt8
    let receiver: UInt8
    let sequence: UInt16
    let flags: UInt8
    let set: UInt8
    let command: UInt8
    let payload: [UInt8]

    init(
        sender: UInt8 = 2, receiver: UInt8 = 1, sequence: UInt16 = 0,
        flags: UInt8 = 0x40, set: UInt8, command: UInt8, payload: [UInt8] = []
    ) {
        self.sender = sender
        self.receiver = receiver
        self.sequence = sequence
        self.flags = flags
        self.set = set
        self.command = command
        self.payload = payload
    }

    func encoded() -> [UInt8] {
        precondition(payload.count <= 1010)
        var bytes: [UInt8] = [0x55] + DJIBytes.littleEndian(UInt16(payload.count + 13) | 0x0400)
        bytes.append(Self.crc8(bytes))
        bytes += [sender, receiver] + DJIBytes.littleEndian(sequence) + [flags, set, command] + payload
        return bytes + DJIBytes.littleEndian(Self.crc16(bytes))
    }

    static func decode(_ bytes: [UInt8]) -> DUMLFrame? {
        guard bytes.count >= 13, bytes.count <= 1023, bytes[0] == 0x55,
            DJIBytes.word(bytes, 1) == UInt16(bytes.count) | 0x0400,
            crc8(Array(bytes.prefix(3))) == bytes[3],
            crc16(Array(bytes.dropLast(2))) == DJIBytes.word(bytes, bytes.count - 2)
        else { return nil }
        return DUMLFrame(
            sender: bytes[4], receiver: bytes[5], sequence: DJIBytes.word(bytes, 6),
            flags: bytes[8], set: bytes[9], command: bytes[10], payload: Array(bytes[11..<bytes.count - 2]))
    }

    static func crc8(_ bytes: [UInt8]) -> UInt8 {
        var crc: UInt8 = 0x77
        for byte in bytes {
            crc ^= byte
            for _ in 0..<8 { crc = crc & 1 == 0 ? crc >> 1 : (crc >> 1) ^ 0x8c }
        }
        return crc
    }

    static func crc16(_ bytes: [UInt8]) -> UInt16 {
        var crc: UInt16 = 0x3692
        for byte in bytes {
            crc ^= UInt16(byte)
            for _ in 0..<8 { crc = crc & 1 == 0 ? crc >> 1 : (crc >> 1) ^ 0x8408 }
        }
        return crc
    }
}
