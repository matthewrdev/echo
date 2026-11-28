import Foundation

struct DJISerial {
    let bytes: [UInt8]
    let tag: UInt8

    static func read(_ bytes: [UInt8]) -> DJISerial? {
        var best: DJISerial?
        var start = 0
        while start < bytes.count {
            guard isCharacter(bytes[start]) else {
                start += 1
                continue
            }
            var end = start
            while end < bytes.count && isCharacter(bytes[end]) { end += 1 }
            let count = end - start
            if start > 0, (12...24).contains(count), count > (best?.bytes.count ?? 0) {
                best = DJISerial(bytes: Array(bytes[start..<end]), tag: bytes[start - 1])
            }
            start = end
        }
        return best
    }

    var response: [UInt8] { [0, 0, tag] + bytes + [0] }

    private static func isCharacter(_ byte: UInt8) -> Bool {
        (48...57).contains(byte) || (65...90).contains(byte)
    }
}
