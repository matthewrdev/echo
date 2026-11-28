import Foundation

// Wire formats adapted from KonradIT/osmosis. See licenses/Osmosis.txt.
enum DJIBytes {
    static func word(_ bytes: [UInt8], _ offset: Int) -> UInt16 {
        UInt16(bytes[offset]) | UInt16(bytes[offset + 1]) << 8
    }

    static func integer(_ bytes: [UInt8], _ offset: Int) -> UInt32 {
        UInt32(word(bytes, offset)) | UInt32(word(bytes, offset + 2)) << 16
    }

    static func littleEndian(_ value: UInt16) -> [UInt8] {
        [UInt8(truncatingIfNeeded: value), UInt8(truncatingIfNeeded: value >> 8)]
    }

    static func littleEndian(_ value: UInt32) -> [UInt8] {
        littleEndian(UInt16(truncatingIfNeeded: value)) + littleEndian(UInt16(truncatingIfNeeded: value >> 16))
    }

    static func hex(_ value: String) -> [UInt8] {
        let chars = Array(value.utf8)
        precondition(chars.count.isMultiple(of: 2))
        return stride(from: 0, to: chars.count, by: 2).map {
            UInt8(String(decoding: chars[$0..<$0 + 2], as: UTF8.self), radix: 16)!
        }
    }

    static func string(_ value: String) -> [UInt8] {
        let bytes = Array(value.utf8)
        precondition(bytes.count <= 255)
        return [UInt8(bytes.count)] + bytes
    }

    static func responseString(_ bytes: [UInt8]) -> String? {
        guard bytes.count >= 2, bytes[0] == 0 else { return nil }
        let count = Int(bytes[1])
        guard count > 0, count + 2 <= bytes.count else { return nil }
        return String(bytes: bytes[2..<2 + count], encoding: .utf8)
    }
}
