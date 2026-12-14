import AppKit
import EchoDensity

extension TexelDensity {
    package init?(surface: Surface?, uvs: [[Double]], texture: NSImage?) {
        guard let surface, uvs.count == surface.vertices.count,
            let image = texture?.cgImage(forProposedRect: nil, context: nil, hints: nil)
        else { return nil }
        self.init(surface: surface, uvs: uvs, width: image.width, height: image.height)
    }

    package init?(surface: Surface, uvs: [[Double]], width: Int, height: Int) {
        guard width > 0, height > 0, uvs.count == surface.vertices.count else { return nil }
        self.init(
            faceCount: surface.faces.count, width: width, height: height,
            face: { index in
                let face = surface.faces[index]
                return SIMD3(face[0], face[1], face[2])
            },
            point: { index in
                let v = surface.vertices[index]
                return SIMD3(v[0], v[1], v[2])
            }, uv: { SIMD2(uvs[$0][0], uvs[$0][1]) })
    }
}
