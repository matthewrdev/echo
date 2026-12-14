import EchoDensity
import EchoRendering
import SceneKit

enum TexelDensityRecolour {
    @MainActor
    static func apply(_ scale: TexelDensityScale, density: TexelDensity, to node: SCNNode) async throws {
        guard let original = node.geometry, let vertices = original.sources(for: .vertex).first,
            vertices.vectorCount == density.perFace.count * 3
        else { return }
        let name: String? = scale == .absolute ? nil : "density-auto"
        guard original.name != name else { return }
        let source = try await colours(scale, density: density)
        try Task.checkCancellation()
        guard node.geometry === original else { return }
        let geometry = SCNGeometry(sources: [vertices, source], elements: original.elements)
        geometry.name = name
        geometry.materials = original.materials
        node.geometry = geometry
    }

    private static func colours(_ scale: TexelDensityScale, density: TexelDensity) async throws -> SCNGeometrySource {
        var values = [SIMD4<Float>]()
        values.reserveCapacity(density.perFace.count * 3)
        for (index, value) in density.perFace.enumerated() {
            if index.isMultiple(of: 4096) { try Task.checkCancellation() }
            let colour = SIMD4(scale.colour(value), 1)
            values.append(colour)
            values.append(colour)
            values.append(colour)
        }
        return SCNGeometrySource(
            data: values.withUnsafeBufferPointer { Data(buffer: $0) },
            semantic: .color, vectorCount: values.count, usesFloatComponents: true,
            componentsPerVector: 4, bytesPerComponent: MemoryLayout<Float>.size,
            dataOffset: 0, dataStride: MemoryLayout<SIMD4<Float>>.stride)
    }
}
