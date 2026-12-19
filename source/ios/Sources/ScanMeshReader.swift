import ARKit
import EchoMobile

enum ScanMeshReader {
    static func append(_ anchor: ARMeshAnchor, to scan: inout LiDARScan) throws {
        let source = anchor.geometry.vertices
        let faces = anchor.geometry.faces
        let width = faces.bytesPerIndex
        guard source.format == .float3, source.stride >= 12, source.offset >= 0,
            source.count > 0, source.offset + (source.count - 1) * source.stride + 12 <= source.buffer.length,
            faces.indexCountPerPrimitive == 3, width == 2 || width == 4,
            faces.count * 3 * width <= faces.buffer.length
        else {
            throw MobileError("This device returned an unsupported mesh format.")
        }
        let data = UnsafeRawPointer(source.buffer.contents())
        let vertices = (0..<source.count).map { index in
            let point = data.advanced(by: source.offset + source.stride * index)
            return SIMD3<Float>(
                point.loadUnaligned(as: Float.self), point.loadUnaligned(fromByteOffset: 4, as: Float.self),
                point.loadUnaligned(fromByteOffset: 8, as: Float.self))
        }
        let indices = UnsafeRawPointer(faces.buffer.contents())
        let corners = (0..<(3 * faces.count)).map { index in
            width == 4
                ? indices.loadUnaligned(fromByteOffset: index * width, as: UInt32.self)
                : UInt32(indices.loadUnaligned(fromByteOffset: index * width, as: UInt16.self))
        }
        try scan.append(vertices: vertices, corners: corners, transform: anchor.transform)
    }

    static func wireframe(_ anchor: ARMeshAnchor) -> SCNGeometry? {
        let vertices = anchor.geometry.vertices
        let faces = anchor.geometry.faces
        guard vertices.format == .float3, faces.count > 0, faces.indexCountPerPrimitive == 3 else { return nil }
        let source = SCNGeometrySource(
            data: Data(bytes: vertices.buffer.contents(), count: vertices.buffer.length),
            semantic: .vertex, vectorCount: vertices.count, usesFloatComponents: true, componentsPerVector: 3,
            bytesPerComponent: 4, dataOffset: vertices.offset, dataStride: vertices.stride)
        let element = SCNGeometryElement(
            data: Data(bytes: faces.buffer.contents(), count: faces.count * 3 * faces.bytesPerIndex),
            primitiveType: .triangles, primitiveCount: faces.count, bytesPerIndex: faces.bytesPerIndex)
        let material = SCNMaterial()
        material.diffuse.contents = UIColor.systemMint.withAlphaComponent(0.62)
        material.lightingModel = .constant
        material.fillMode = .lines
        material.isDoubleSided = true
        let geometry = SCNGeometry(sources: [source], elements: [element])
        geometry.materials = [material]
        return geometry
    }
}
