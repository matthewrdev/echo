import EchoDensity
import EchoMobile
import ImageIO
import SceneKit
import UIKit

struct ReviewDensity: Sendable {
    let values: TexelDensity
    let metric: Bool
    private let positions: Data
    private let indices: Data

    init?(mesh: MobileMesh, metric: Bool) {
        // The viewer uses a thumbnail. Measure the full embedded atlas instead.
        guard let source = CGImageSourceCreateWithData(mesh.texture as CFData, nil),
            let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
            let width = properties[kCGImagePropertyPixelWidth] as? Int,
            let height = properties[kCGImagePropertyPixelHeight] as? Int
        else { return nil }
        self.init(
            positions: mesh.positions, indices: mesh.indices, coordinates: mesh.textureCoordinates,
            width: width, height: height, metric: metric)
    }

    init?(positions: Data, indices: Data, coordinates: Data, width: Int, height: Int, metric: Bool) {
        let measured = positions.withUnsafeBytes { points in
            indices.withUnsafeBytes { faces in
                coordinates.withUnsafeBytes { uv in
                    TexelDensity(
                        faceCount: indices.count / 12, width: width, height: height,
                        face: { index in
                            let start = index * 12
                            return SIMD3(
                                Int(faces.loadUnaligned(fromByteOffset: start, as: UInt32.self)),
                                Int(faces.loadUnaligned(fromByteOffset: start + 4, as: UInt32.self)),
                                Int(faces.loadUnaligned(fromByteOffset: start + 8, as: UInt32.self)))
                        },
                        point: { index in
                            let start = index * 12
                            return SIMD3(
                                Double(points.loadUnaligned(fromByteOffset: start, as: Float.self)),
                                Double(points.loadUnaligned(fromByteOffset: start + 4, as: Float.self)),
                                Double(points.loadUnaligned(fromByteOffset: start + 8, as: Float.self)))
                        },
                        uv: { index in
                            SIMD2<Double>(uv.loadUnaligned(fromByteOffset: index * 8, as: SIMD2<Float>.self))
                        })
                }
            }
        }
        guard let measured else { return nil }
        self.positions = positions
        self.indices = indices
        self.metric = metric
        values = measured
    }

    func geometry(scale: TexelDensityScale) async throws -> SCNGeometry {
        // Expand shared vertices once per face to avoid interpolating across UV seams.
        let count = values.perFace.count * 3
        var data = Data(count: count * 28)
        try data.withUnsafeMutableBytes { (vertices: UnsafeMutableRawBufferPointer) in
            try positions.withUnsafeBytes { points in
                try indices.withUnsafeBytes { faces in
                    for (face, value) in values.perFace.enumerated() {
                        if face.isMultiple(of: 4096) { try Task.checkCancellation() }
                        let colour = SIMD4<Float>(scale.colour(value), 1)
                        for corner in 0..<3 {
                            let index = face * 3 + corner
                            let vertex = Int(faces.loadUnaligned(fromByteOffset: index * 4, as: UInt32.self))
                            let offset = index * 28
                            let source = UnsafeRawBufferPointer(rebasing: points[vertex * 12..<(vertex + 1) * 12])
                            vertices[offset..<(offset + 12)].copyBytes(from: source)
                            vertices.storeBytes(of: colour, toByteOffset: offset + 12, as: SIMD4<Float>.self)
                        }
                    }
                }
            }
        }
        let points = SCNGeometrySource(
            data: data, semantic: .vertex, vectorCount: count, usesFloatComponents: true,
            componentsPerVector: 3, bytesPerComponent: 4, dataOffset: 0, dataStride: 28)
        let colours = SCNGeometrySource(
            data: data, semantic: .color, vectorCount: count, usesFloatComponents: true,
            componentsPerVector: 4, bytesPerComponent: 4, dataOffset: 12, dataStride: 28)
        let faces = SCNGeometryElement(indices: Array(0..<UInt32(count)), primitiveType: .triangles)
        let geometry = SCNGeometry(sources: [points, colours], elements: [faces])
        let material = SCNMaterial()
        material.lightingModel = .constant
        material.isDoubleSided = true
        material.diffuse.contents = UIColor.white
        geometry.materials = [material]
        return geometry
    }
}
