import CoreGraphics
import Foundation

public enum TextureAtlasWireframe {
    public static func paths(surface: MobileAtlasGeometry, artifact: MobileAtlasArtifact) throws -> [CGPath] {
        try paths(surface: surface, uvs: artifact.uvs, width: artifact.size, height: artifact.size)
    }

    public static func paths(surface: MobileAtlasGeometry, uvs: [[Double]], width: Int, height: Int) throws -> [CGPath]
    {
        guard width > 0, height > 0, uvs.count == surface.vertexCount else {
            throw MobileError("Atlas dimensions or UV coordinates are invalid.")
        }
        var paths: [CGPath] = []
        var path = CGMutablePath()
        for (index, face) in surface.faces.enumerated() {
            if index % 1024 == 0 { try Task.checkCancellation() }
            guard face.count == 3, face.allSatisfy({ uvs.indices.contains($0) }) else {
                throw MobileError("Atlas contains an invalid triangle.")
            }
            for (corner, vertex) in face.enumerated() {
                let uv = uvs[vertex]
                guard uv.count >= 2, uv[0].isFinite, uv[1].isFinite else {
                    throw MobileError("Atlas contains invalid UV coordinates.")
                }
                // Saved UVs and the flipped image canvas both start at the top left.
                let point = CGPoint(x: uv[0] * Double(width), y: uv[1] * Double(height))
                if corner == 0 {
                    path.move(to: point)
                } else {
                    path.addLine(to: point)
                }
            }
            path.closeSubpath()
            // Small batches avoid Quartz's expensive stroke union for a whole dense atlas.
            if (index + 1) % 256 == 0 {
                paths.append(path.copy()!)
                path = CGMutablePath()
            }
        }
        if !path.isEmpty { paths.append(path.copy()!) }
        return paths
    }
}
