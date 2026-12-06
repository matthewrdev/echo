import Foundation

struct GlbContainer {
    let data: Data
    let root: [String: Any]
    let binaryRange: Range<Int>
    let jsonBytes: Int

    init(data: Data) throws {
        func integer(_ offset: Int) throws -> Int {
            guard offset >= 0, offset <= data.count - 4 else {
                throw ModelRenderError(message: "Truncated GLB.")
            }
            return data.withUnsafeBytes {
                Int(UInt32(littleEndian: $0.loadUnaligned(fromByteOffset: offset, as: UInt32.self)))
            }
        }
        guard data.count >= 20, try integer(0) == 0x4654_6c67,
            try integer(4) == 2, try integer(8) == data.count,
            try integer(16) == 0x4e4f_534a
        else { throw ModelRenderError(message: "Expected a GLB 2 file.") }
        let length = try integer(12)
        guard length <= data.count - 20,
            let root = try JSONSerialization.jsonObject(with: data.subdata(in: 20..<(20 + length))) as? [String: Any]
        else { throw ModelRenderError(message: "Invalid GLB JSON chunk.") }
        var offset = 20 + length
        var binary = offset..<offset
        while offset < data.count {
            let count = try integer(offset)
            let type = try integer(offset + 4)
            guard count <= data.count - offset - 8 else {
                throw ModelRenderError(message: "GLB chunk exceeds the file.")
            }
            if type == 0x004e_4942 { binary = (offset + 8)..<(offset + 8 + count) }
            offset += 8 + count
        }
        self.data = data
        self.root = root
        binaryRange = binary
        jsonBytes = length
    }

    func bufferView(_ index: Int) -> Data? {
        let views = root["bufferViews"] as? [[String: Any]] ?? []
        guard views.indices.contains(index) else { return nil }
        let view = views[index]
        let offset = view["byteOffset"] as? Int ?? 0
        guard (view["buffer"] as? Int ?? 0) == 0,
            let count = view["byteLength"] as? Int, count >= 0, offset >= 0,
            offset <= binaryRange.count, count <= binaryRange.count - offset
        else { return nil }
        let start = binaryRange.lowerBound + offset
        return data.subdata(in: start..<(start + count))
    }
}
