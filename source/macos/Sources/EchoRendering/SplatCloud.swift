import Foundation
import simd

package struct SplatCloud {
    let positions: [SIMD3<Float>]
    let records: Data
    let centre: SIMD3<Float>
    let radius: Float
    package var count: Int { positions.count }

    package static func open(_ url: URL) async throws -> SplatCloud {
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        return try SplatCloud(data: Data(contentsOf: url, options: .mappedIfSafe))
    }

    init(data: Data) throws {
        guard !data.isEmpty, data.count.isMultiple(of: 32), data.count / 32 <= 10_000_000 else {
            throw ModelRenderError(message: "Expected 1 to 10 million 32-byte Gaussian records.")
        }
        var points: [SIMD3<Float>] = []
        points.reserveCapacity(data.count / 32)
        var low = SIMD3<Float>(repeating: .infinity)
        var high = -low
        try data.withUnsafeBytes { (raw: UnsafeRawBufferPointer) in
            for offset in stride(from: 0, to: raw.count, by: 32) {
                if offset % 131072 == 0 { try Task.checkCancellation() }
                func component(_ i: Int) -> Float {
                    Float(
                        bitPattern: UInt32(
                            littleEndian: raw.loadUnaligned(fromByteOffset: offset + 4 * i, as: UInt32.self)))
                }
                let p = SIMD3(component(0), component(1), component(2))
                let scale = SIMD3(component(3), component(4), component(5))
                let size = scale.max()
                guard p.x.isFinite, p.y.isFinite, p.z.isFinite, scale.x > 0, scale.y > 0, scale.z > 0,
                    size.isFinite, size < 1e15
                else {
                    throw ModelRenderError(message: "Invalid position or scale in Gaussian \(offset/32+1).")
                }
                points.append(p)
                low = simd_min(low, p - size * 3)
                high = simd_max(high, p + size * 3)
            }
        }
        let span = simd_length(high - low)
        guard span.isFinite, span > 0 else { throw ModelRenderError(message: "Invalid Gaussian bounds.") }
        centre = low + (high - low) * 0.5
        radius = span * 0.5
        positions = points
        records = data
    }

    // Back-to-front bucket sort keeps reorientation linear in the number of records.
    func order(back: SIMD3<Float>) -> [UInt32] {
        var bins = [Int](repeating: 0, count: 65536)
        let factor = Float(32767) / radius
        let keys = positions.map { point -> Int in
            let key = Int(min(65535, max(0, 32768 + simd_dot(point - centre, back) * factor)))
            bins[key] += 1
            return key
        }
        var total = 0
        for i in bins.indices {
            total += bins[i]
            bins[i] = total
        }
        var result = [UInt32](repeating: 0, count: positions.count)
        for i in keys.indices.reversed() {
            let key = keys[i]
            bins[key] -= 1
            result[bins[key]] = UInt32(i)
        }
        return result
    }
}
