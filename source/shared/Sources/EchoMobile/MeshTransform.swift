import Foundation
import simd

public enum MeshTransform {
    public static func apply(_ mesh: MobileMesh, scale: Double, yawDegrees: Double) throws -> MobileMesh {
        guard scale.isFinite, scale > 0, yawDegrees.isFinite else {
            throw MobileError("Use a positive scale and finite rotation.")
        }
        let angle = yawDegrees * .pi / 180
        var data = Data()
        for point in MobileMeshEditing.vertices(mesh) {
            let transformed =
                SIMD3(
                    point.x * cos(angle) + point.z * sin(angle), point.y,
                    -point.x * sin(angle) + point.z * cos(angle)) * scale
            for component in [transformed.x, transformed.y, transformed.z] {
                guard component.isFinite, abs(component) < Double(Float.greatestFiniteMagnitude) else {
                    throw MobileError("The transformed model exceeds the supported coordinate range.")
                }
                var word = Float(component).bitPattern.littleEndian
                withUnsafeBytes(of: &word) { data.append(contentsOf: $0) }
            }
        }
        return MobileMesh(
            positions: data, textureCoordinates: mesh.textureCoordinates, indices: mesh.indices,
            texture: mesh.texture, vertexCount: mesh.vertexCount, triangleCount: mesh.triangleCount)
    }
}
