import Foundation

/// Reads the engine's packed per-face flags (`vegetation.bin`): "EFF1", a count, then LSB-first bits.
struct FaceFlagsReader {
    private let magic: UInt32 = 0x3146_4645

    func read(_ file: URL) throws -> [Bool] {
        let data = try Data(contentsOf: file, options: .mappedIfSafe)
        guard data.count >= 8 else { throw CLIError(message: "Face flags are truncated.") }
        let header = data.withUnsafeBytes { bytes in
            (
                UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: 0, as: UInt32.self)),
                Int(Int32(littleEndian: bytes.loadUnaligned(fromByteOffset: 4, as: Int32.self)))
            )
        }
        guard header.0 == magic, header.1 >= 0, data.count - 8 == (header.1 + 7) / 8 else {
            throw CLIError(message: "Unsupported face flags.")
        }
        var values = [Bool](repeating: false, count: header.1)
        data.withUnsafeBytes { (bytes: UnsafeRawBufferPointer) in
            for index in values.indices {
                let packed: UInt8 = bytes[8 + index / 8]
                values[index] = packed & (UInt8(1) << UInt8(index % 8)) != 0
            }
        }
        return values
    }
}
