import Foundation
import ImageIO
import UniformTypeIdentifiers
import simd

public struct LiDARScan: Codable, Sendable {
    public let version: Int
    public let photos: [ScanPhoto]
    public private(set) var positions = Data()
    public private(set) var indices = Data()
    public var triangleCount: Int { indices.count / 12 }
    public var vertexCount: Int { positions.count / 12 }

    public init(photos: [ScanPhoto]) {
        version = 1
        self.photos = photos
    }

    public mutating func append(vertices: [SIMD3<Float>], corners: [UInt32], transform: simd_float4x4) throws {
        guard corners.count.isMultiple(of: 3), vertexCount + vertices.count <= 1_000_000,
            triangleCount + corners.count / 3 <= 500_000,
            corners.allSatisfy({ Int($0) < vertices.count })
        else {
            throw MobileError("Invalid scan or more than 500,000 triangles. Scan a smaller area.")
        }
        let base = UInt32(vertexCount)
        var transformed = Data(capacity: vertices.count * 12)
        for vertex in vertices {
            let point = transform * SIMD4(vertex, 1)
            for value in [point.x, point.y, point.z] {
                guard value.isFinite, abs(value) < 1e6 else { throw MobileError("Invalid scan coordinate.") }
                withUnsafeBytes(of: value.bitPattern.littleEndian) { transformed.append(contentsOf: $0) }
            }
        }
        positions.append(transformed)
        for corner in corners {
            withUnsafeBytes(of: (base + corner).littleEndian) { indices.append(contentsOf: $0) }
        }
    }

    public func validate() throws {
        guard version == 1, (1...1_000_000).contains(vertexCount), (1...500_000).contains(triangleCount),
            positions.count.isMultiple(of: 12), indices.count.isMultiple(of: 12), photos.count <= 30
        else {
            throw MobileError("Unsupported scan or missing mesh. Scan more surfaces before saving.")
        }
        try positions.withUnsafeBytes { bytes in
            for offset in stride(from: 0, to: bytes.count, by: 4) {
                let value = Float(
                    bitPattern: UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset, as: UInt32.self)))
                guard value.isFinite, abs(value) < 1e6 else { throw MobileError("Invalid scan vertex.") }
            }
        }
        try indices.withUnsafeBytes { bytes in
            for offset in stride(from: 0, to: bytes.count, by: 4) {
                let index = UInt32(littleEndian: bytes.loadUnaligned(fromByteOffset: offset, as: UInt32.self))
                guard Int(index) < vertexCount else { throw MobileError("Invalid scan triangle.") }
            }
        }
        for photo in photos {
            guard photo.cameraToWorld.count == 16, photo.intrinsics.count == 9,
                photo.cameraToWorld.allSatisfy(\.isFinite), photo.intrinsics.allSatisfy(\.isFinite),
                photo.jpeg.starts(with: [0xff, 0xd8])
            else { throw MobileError("Invalid scan photograph.") }
        }
    }

    public func model() throws -> Data {
        try validate()
        let bytes = NSMutableData()
        guard
            let context = CGContext(
                data: nil, width: 1, height: 1, bitsPerComponent: 8, bytesPerRow: 4,
                space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue),
            let destination = CGImageDestinationCreateWithData(bytes, UTType.png.identifier as CFString, 1, nil)
        else { throw MobileError("Cannot prepare scan material.") }
        context.setFillColor(red: 0.74, green: 0.8, blue: 0.86, alpha: 1)
        context.fill(CGRect(x: 0, y: 0, width: 1, height: 1))
        guard let image = context.makeImage() else { throw MobileError("Cannot draw scan material.") }
        CGImageDestinationAddImage(destination, image, nil)
        guard CGImageDestinationFinalize(destination) else { throw MobileError("Cannot finish scan material.") }
        let mesh = MobileMesh(
            positions: positions, textureCoordinates: Data(count: vertexCount * 8),
            indices: indices, texture: bytes as Data, vertexCount: vertexCount, triangleCount: triangleCount)
        return try MobileMeshEncoder().encodeScan(mesh)
    }
}
