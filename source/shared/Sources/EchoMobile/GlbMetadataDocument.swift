import Foundation

public enum GlbMetadataDocument {
    public static func replacing(
        in bytes: Data, metadata: EchoGlbMetadata?,
        groups: Set<EchoGlbMetadataGroup> = Set(EchoGlbMetadataGroup.allCases)
    ) throws -> Data {
        func uint(_ offset: Int) -> UInt32 {
            bytes.withUnsafeBytes { UInt32(littleEndian: $0.loadUnaligned(fromByteOffset: offset, as: UInt32.self)) }
        }
        guard bytes.count >= 20, uint(0) == 0x4654_6c67, uint(4) == 2, UInt64(uint(8)) == bytes.count else {
            throw MobileError("Invalid GLB header.")
        }
        let length = Int(uint(12))
        guard uint(16) == 0x4e4f_534a, length <= 16 * 1024 * 1024,
            length.isMultiple(of: 4), length <= bytes.count - 20,
            var root = try JSONSerialization.jsonObject(with: bytes.subdata(in: 20..<(20 + length))) as? [String: Any]
        else { throw MobileError("Invalid or oversized GLB JSON chunk.") }
        var extras = root["extras"] as? [String: Any] ?? [:]
        if metadata == nil && extras["echo"] == nil { return bytes }
        if var metadata {
            guard root["extras"] == nil || root["extras"] is [String: Any] else {
                throw MobileError("Cannot add Echo metadata to non-object GLB extras.")
            }
            metadata.quality.triangleCount = try triangleCount(root)
            let encoded =
                try JSONSerialization.jsonObject(with: JSONEncoder().encode(metadata)) as? [String: Any] ?? [:]
            let keys = Set(groups.flatMap(\.keys) + ["format", "schemaVersion"])
            extras["echo"] = encoded.filter { keys.contains($0.key) }
            root["extras"] = extras
        } else {
            extras.removeValue(forKey: "echo")
            root["extras"] = extras.isEmpty ? nil : extras
        }
        var json = try JSONSerialization.data(withJSONObject: root, options: [.sortedKeys])
        while !json.count.isMultiple(of: 4) { json.append(32) }
        let total = 20 + json.count + bytes.count - 20 - length
        guard total <= UInt32.max else { throw MobileError("Metadata would exceed the GLB size limit.") }
        var result = Data()
        for value in [UInt32(0x4654_6c67), 2, UInt32(total), UInt32(json.count), 0x4e4f_534a] {
            var little = value.littleEndian
            withUnsafeBytes(of: &little) { result.append(contentsOf: $0) }
        }
        result.append(json)
        result.append(bytes.suffix(from: 20 + length))
        return result
    }

    public static func preview(in bytes: Data, metadata: EchoGlbMetadata) throws -> Data {
        let complete = try replacing(in: bytes, metadata: metadata)
        let length = complete.withUnsafeBytes {
            Int(UInt32(littleEndian: $0.loadUnaligned(fromByteOffset: 12, as: UInt32.self)))
        }
        guard
            let root = try JSONSerialization.jsonObject(with: complete.subdata(in: 20..<(20 + length)))
                as? [String: Any],
            let extras = root["extras"] as? [String: Any], let echo = extras["echo"]
        else {
            throw MobileError("Could not prepare metadata preview.")
        }
        return try JSONSerialization.data(withJSONObject: echo, options: [.sortedKeys])
    }

    private static func triangleCount(_ root: [String: Any]) throws -> Int? {
        guard let meshes = root["meshes"] as? [[String: Any]], let accessors = root["accessors"] as? [[String: Any]]
        else { return nil }
        var count = 0
        for mesh in meshes {
            guard let primitives = mesh["primitives"] as? [[String: Any]] else { return nil }
            for primitive in primitives {
                guard (primitive["mode"] as? Int ?? 4) == 4, let index = primitive["indices"] as? Int else {
                    return nil
                }
                guard accessors.indices.contains(index), let indices = accessors[index]["count"] as? Int, indices >= 0,
                    indices / 3 <= Int.max - count
                else { throw MobileError("Invalid GLB index accessor.") }
                count += indices / 3
            }
        }
        return count
    }
}
