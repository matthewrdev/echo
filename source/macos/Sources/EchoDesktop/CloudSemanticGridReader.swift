import Foundation

/// Reads `cloud-semantics/grid.bin` as written by the engine's CloudSemanticGridStore.
struct CloudSemanticGridReader {
    private let magic: Int32 = 0x3147_5343
    private let headerBytes = 16
    private let recordBytes = 21

    func read(_ file: URL) throws -> CloudSemanticGrid {
        let data = try Data(contentsOf: file, options: .mappedIfSafe)
        guard data.count >= headerBytes else { throw CLIError(message: "Cloud semantic grid is truncated.") }
        return try data.withUnsafeBytes { bytes in
            let version = Int32(littleEndian: bytes.loadUnaligned(fromByteOffset: 0, as: Int32.self))
            let cellSize = Double(
                bitPattern: UInt64(littleEndian: bytes.loadUnaligned(fromByteOffset: 4, as: UInt64.self)))
            let count = Int(Int32(littleEndian: bytes.loadUnaligned(fromByteOffset: 12, as: Int32.self)))
            let valid = version == magic && cellSize.isFinite && cellSize > 0 && count >= 0
            guard valid, data.count - headerBytes == count * recordBytes else {
                throw CLIError(message: "Unsupported cloud semantic grid.")
            }
            var keys = [Int64](repeating: 0, count: count)
            var counts = [Int32](repeating: 0, count: count)
            var vegetation = [Float](repeating: 0, count: count)
            var rock = [Float](repeating: 0, count: count)
            var multipleViews = [Bool](repeating: false, count: count)
            for index in 0..<count {
                if index.isMultiple(of: 65536) { try Task.checkCancellation() }
                let offset = headerBytes + index * recordBytes
                keys[index] = Int64(littleEndian: bytes.loadUnaligned(fromByteOffset: offset, as: Int64.self))
                counts[index] = Int32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset + 8, as: Int32.self))
                vegetation[index] = Float(
                    bitPattern: UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset + 12, as: UInt32.self)))
                rock[index] = Float(
                    bitPattern: UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset + 16, as: UInt32.self)))
                multipleViews[index] = bytes[offset + 20] != 0
            }
            return CloudSemanticGrid(
                cellSize: cellSize, keys: keys, counts: counts, vegetation: vegetation, rock: rock,
                multipleViews: multipleViews)
        }
    }
}
