import Foundation

public struct MobileMesh: Sendable {
    public let positions: Data
    public let textureCoordinates: Data
    public let indices: Data
    public let texture: Data
    public let vertexCount: Int
    public let triangleCount: Int
}
