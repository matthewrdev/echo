import Foundation
import simd

public struct ScanPhoto: Codable, Sendable {
    public let cameraToWorld: [Float]
    public let intrinsics: [Float]
    public let jpeg: Data

    public init(cameraToWorld: simd_float4x4, intrinsics: simd_float3x3, jpeg: Data) {
        self.cameraToWorld = (0..<16).map { cameraToWorld[$0 / 4][$0 % 4] }
        self.intrinsics = (0..<9).map { intrinsics[$0 / 3][$0 % 3] }
        self.jpeg = jpeg
    }
}
