import Foundation

struct DUMLStream {
    private var pending: [UInt8] = []
    private(set) var invalidChecksums = 0
    var bufferedByteCount: Int { pending.count }

    mutating func append(_ bytes: [UInt8]) -> [DUMLFrame] {
        invalidChecksums = 0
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
                    invalidChecksums += inner.invalidChecksums
                }
                offset += count
            } else {
                invalidChecksums += 1
                offset += 1
            }
        }
        pending = Array(pending.dropFirst(offset))
        return frames
    }
}
