import Foundation

public struct MobileMesh: Sendable {
    public static func coverageSurface(vertices: [[Double]], faces: [[Int]]) throws -> MobileMesh {
        guard !vertices.isEmpty, !faces.isEmpty, vertices.count <= Int(UInt32.max) else {
            throw MobileError("Invalid coverage mesh size.")
        }
        var positions = Data(capacity: vertices.count * 12)
        var indices = Data(capacity: faces.count * 12)
        for (index, vertex) in vertices.enumerated() {
            if index.isMultiple(of: 4096) { try Task.checkCancellation() }
            guard vertex.count == 3, vertex.allSatisfy({ $0.isFinite && abs($0) < 1e10 }) else {
                throw MobileError("Invalid coverage vertex.")
            }
            for coordinate in vertex {
                withUnsafeBytes(of: Float(coordinate)) { positions.append(contentsOf: $0) }
            }
        }
        for (index, face) in faces.enumerated() {
            if index.isMultiple(of: 4096) { try Task.checkCancellation() }
            guard face.count == 3, face.allSatisfy(vertices.indices.contains) else {
                throw MobileError("Invalid coverage triangle.")
            }
            for corner in face {
                withUnsafeBytes(of: UInt32(corner)) { indices.append(contentsOf: $0) }
            }
        }
        return MobileMesh(
            positions: positions, textureCoordinates: Data(), indices: indices, texture: Data(),
            vertexCount: vertices.count, triangleCount: faces.count)
    }

    public let positions: Data
    public let textureCoordinates: Data
    public let indices: Data
    public let texture: Data
    public let vertexCount: Int
    public let triangleCount: Int
}
