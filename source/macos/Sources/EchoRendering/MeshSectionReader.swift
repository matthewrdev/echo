import SceneKit
import simd

/// Captures the immutable buffers of Echo's indexed triangle geometry for background slicing.
package struct MeshSectionReader {
    let positions: Data
    let indices: Data
    let offset: Int
    let stride: Int
    let component: Int
    let count: Int
    let vertexCount: Int

    package init?(_ geometry: SCNGeometry) {
        guard let source = geometry.sources(for: .vertex).first, source.usesFloatComponents,
            source.componentsPerVector >= 3, [4, 8].contains(source.bytesPerComponent),
            geometry.elements.count == 1, let element = geometry.elements.first,
            element.primitiveType == .triangles, element.bytesPerIndex == 4
        else { return nil }
        positions = source.data
        indices = element.data
        offset = source.dataOffset
        stride = source.dataStride
        component = source.bytesPerComponent
        count = element.primitiveCount
        vertexCount = source.vectorCount
    }

    package func sections(normal: SIMD3<Double>, level: Double, interval: Double?) async throws -> [MeshSection] {
        try slice(normal: normal, level: level, interval: interval)
    }

    func slice(normal: SIMD3<Double>, level: Double, interval: Double?) throws -> [MeshSection] {
        var result: [MeshSection] = []
        if let interval, !interval.isFinite || interval <= 0 {
            throw ModelRenderError(message: "Enter a positive contour interval.")
        }
        guard level.isFinite else { throw CocoaError(.fileReadCorruptFile) }
        try forEachTriangle { a, b, c in
            let low = min(a.y, b.y, c.y)
            let high = max(a.y, b.y, c.y)
            var plane = interval.map { (floor((low - level) / $0) + 1) * $0 + level } ?? level
            var iterations = 0
            while interval == nil || plane <= high {
                if let section = MeshSection.intersect(a, b, c, normal: normal, level: plane) {
                    result.append(section)
                }
                guard result.count <= 500_000, iterations < 4096 else {
                    throw ModelRenderError(
                        message: "Too many segments. Increase the interval or choose a smaller mesh.")
                }
                guard let interval else { break }
                plane += interval
                iterations += 1
            }
        }
        return result
    }

    func forEachTriangle(_ visit: (SIMD3<Double>, SIMD3<Double>, SIMD3<Double>) throws -> Void) throws {
        guard count <= indices.count / 12 else { throw CocoaError(.fileReadCorruptFile) }
        try positions.withUnsafeBytes { (vertices: UnsafeRawBufferPointer) in
            try indices.withUnsafeBytes { (faces: UnsafeRawBufferPointer) in
                func vertex(_ i: Int) throws -> SIMD3<Double> {
                    let index = Int(faces.loadUnaligned(fromByteOffset: i * 4, as: UInt32.self))
                    let base = offset + index * stride
                    guard index < vertexCount, base >= 0, base + 3 * component <= vertices.count else {
                        throw CocoaError(.fileReadCorruptFile)
                    }
                    func value(_ j: Int) -> Double {
                        let position = base + j * component
                        if component == 4 {
                            return Double(vertices.loadUnaligned(fromByteOffset: position, as: Float.self))
                        }
                        return vertices.loadUnaligned(fromByteOffset: position, as: Double.self)
                    }
                    return SIMD3(value(0), value(1), value(2))
                }
                for face in 0..<count {
                    if face % 4096 == 0 { try Task.checkCancellation() }
                    let a = try vertex(face * 3)
                    let b = try vertex(face * 3 + 1)
                    let c = try vertex(face * 3 + 2)
                    try visit(a, b, c)
                }
            }
        }
    }
}
