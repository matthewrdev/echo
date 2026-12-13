import Foundation
import zlib

public enum KMZArchive {
    public static func documents(_ data: Data) throws -> [String: Data] {
        guard data.count >= 22, data.count <= 64 * 1024 * 1024 else { throw MobileError("KMZ must be under 64 MB.") }
        func number(_ offset: Int, _ size: Int) throws -> Int {
            guard offset >= 0, offset <= data.count - size else { throw MobileError("Truncated KMZ archive.") }
            return (0..<size).reduce(0) { $0 | Int(data[offset + $1]) << ($1 * 8) }
        }
        var end: Int?
        for index in stride(from: data.count - 22, through: max(0, data.count - 65557), by: -1) {
            if try number(index, 4) == 0x0605_4b50, index + 22 + (try number(index + 20, 2)) == data.count {
                end = index
                break
            }
        }
        guard let end, try number(end + 4, 2) == 0, try number(end + 6, 2) == 0 else {
            throw MobileError("Unsupported KMZ archive.")
        }
        let entries = try number(end + 10, 2)
        var offset = try number(end + 16, 4)
        let directoryEnd = offset + (try number(end + 12, 4))
        guard entries <= 512, directoryEnd == end else { throw MobileError("Invalid or oversized KMZ directory.") }
        var result: [String: Data] = [:]
        var names = Set<String>()
        var total = 0
        for _ in 0..<entries {
            guard try number(offset, 4) == 0x0201_4b50 else { throw MobileError("Invalid KMZ directory entry.") }
            let flags = try number(offset + 8, 2)
            let method = try number(offset + 10, 2)
            let crc = try number(offset + 16, 4)
            let packed = try number(offset + 20, 4)
            let unpacked = try number(offset + 24, 4)
            let nameSize = try number(offset + 28, 2)
            let extraSize = try number(offset + 30, 2)
            let commentSize = try number(offset + 32, 2)
            let local = try number(offset + 42, 4)
            let next = offset + 46 + nameSize + extraSize + commentSize
            guard next <= directoryEnd,
                let name = String(data: data.subdata(in: offset + 46..<offset + 46 + nameSize), encoding: .utf8),
                !name.hasPrefix("/"), !name.contains("\\"), !name.split(separator: "/").contains(".."),
                names.insert(name.lowercased()).inserted,
                flags & 1 == 0, try number(local, 4) == 0x0403_4b50
            else { throw MobileError("Unsafe, encrypted or duplicate KMZ entry.") }
            offset = next
            guard ["kml", "wpml"].contains((name as NSString).pathExtension.lowercased()) else { continue }
            total += unpacked
            guard unpacked <= 16 * 1024 * 1024, total <= 24 * 1024 * 1024 else {
                throw MobileError("KMZ XML exceeds the import limit.")
            }
            let start = local + 30 + (try number(local + 26, 2)) + (try number(local + 28, 2))
            guard start <= data.count, packed <= data.count - start else { throw MobileError("Truncated KMZ data.") }
            let input = data.subdata(in: start..<start + packed)
            let output: Data
            if method == 0 {
                output = input
            } else if method == 8 {
                output = try inflateRaw(input, count: unpacked)
            } else {
                throw MobileError("Unsupported KMZ compression.")
            }
            guard output.count == unpacked, checksum(output) == UInt32(crc) else {
                throw MobileError("KMZ checksum mismatch.")
            }
            result[name] = output
        }
        guard offset == directoryEnd else { throw MobileError("Invalid KMZ directory length.") }
        return result
    }

    private static func inflateRaw(_ input: Data, count: Int) throws -> Data {
        var output = Data(count: max(1, count))
        var stream = z_stream()
        guard inflateInit2_(&stream, -MAX_WBITS, ZLIB_VERSION, Int32(MemoryLayout<z_stream>.size)) == Z_OK else {
            throw MobileError("Cannot decompress KMZ.")
        }
        defer { inflateEnd(&stream) }
        let status = input.withUnsafeBytes { source in
            output.withUnsafeMutableBytes { destination in
                stream.next_in = UnsafeMutablePointer(mutating: source.bindMemory(to: Bytef.self).baseAddress)
                stream.avail_in = uInt(input.count)
                stream.next_out = destination.bindMemory(to: Bytef.self).baseAddress
                stream.avail_out = uInt(max(1, count))
                return inflate(&stream, Z_FINISH)
            }
        }
        guard status == Z_STREAM_END, stream.total_out == count, stream.total_in == input.count else {
            throw MobileError("Invalid compressed KMZ data.")
        }
        return output.prefix(count)
    }

    public static func pack(kml: Data) throws -> Data {
        guard kml.count <= 16 * 1024 * 1024 else { throw MobileError("Export exceeds the KMZ limit.") }
        var output = Data()
        func append(_ value: UInt32, _ bytes: Int) {
            for index in 0..<bytes { output.append(UInt8(truncatingIfNeeded: value >> (index * 8))) }
        }
        let name = Data("doc.kml".utf8)
        let crc = checksum(kml)
        append(0x0403_4b50, 4)
        append(20, 2)
        append(0, 2)
        append(0, 2)
        append(0, 2)
        append(33, 2)
        append(crc, 4)
        append(UInt32(kml.count), 4)
        append(UInt32(kml.count), 4)
        append(UInt32(name.count), 2)
        append(0, 2)
        output.append(name)
        output.append(kml)
        let start = output.count
        append(0x0201_4b50, 4)
        append(20, 2)
        append(20, 2)
        append(0, 2)
        append(0, 2)
        append(0, 2)
        append(33, 2)
        append(crc, 4)
        append(UInt32(kml.count), 4)
        append(UInt32(kml.count), 4)
        append(UInt32(name.count), 2)
        append(0, 2)
        append(0, 2)
        append(0, 2)
        append(0, 2)
        append(0, 4)
        append(0, 4)
        output.append(name)
        let directorySize = output.count - start
        append(0x0605_4b50, 4)
        append(0, 2)
        append(0, 2)
        append(1, 2)
        append(1, 2)
        append(UInt32(directorySize), 4)
        append(UInt32(start), 4)
        append(0, 2)
        return output
    }

    private static func checksum(_ data: Data) -> UInt32 {
        data.withUnsafeBytes { UInt32(crc32(0, $0.bindMemory(to: Bytef.self).baseAddress, uInt(data.count))) }
    }
}
