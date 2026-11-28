import Foundation

struct DUMLStream {
    private var pending: [UInt8] = []

    mutating func append(_ bytes: [UInt8]) -> [DUMLFrame] {
        pending += bytes
        var frames: [DUMLFrame] = []
        var offset = 0
        while offset + 4 <= pending.count {
            guard pending[offset] == 0x55,
                DUMLFrame.crc8(Array(pending[offset..<offset + 3])) == pending[offset + 3]
            else {
                offset += 1
                continue
            }
            let word = DJIBytes.word(pending, offset + 1)
            let count = Int(word & 0x3ff)
            guard word >> 10 == 1, count >= 13 else {
                offset += 1
                continue
            }
            guard offset + count <= pending.count else { break }
            if let frame = DUMLFrame.decode(Array(pending[offset..<offset + count])) {
                frames.append(frame)
                // Session messages contain a second, independently checksummed DUML frame.
                if frame.set == 0x51, frame.command == 1 {
                    var inner = DUMLStream()
                    frames += inner.append(frame.payload)
                }
                offset += count
            } else {
                offset += 1
            }
        }
        pending = Array(pending.dropFirst(offset))
        return frames
    }
}
