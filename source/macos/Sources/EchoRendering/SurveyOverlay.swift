import SceneKit
import simd

package struct SurveyOverlay {
    package let geometry: SCNGeometry
    package let fraction: Double

    package static func calculate(_ reader: MeshSectionReader, sun: SIMD3<Double>?, reference: URL?, tolerance: Double)
        async throws -> SurveyOverlay
    {
        try build(reader, sun: sun, reference: reference, tolerance: tolerance)
    }

    static func build(_ reader: MeshSectionReader, sun: SIMD3<Double>?, reference: URL?, tolerance: Double) throws
        -> SurveyOverlay
    {
        var faces: [SurveyTriangle] = []
        var target = reader
        if let reference {
            let surface = try GlbAssetReader().read(reference).surface
            guard !surface.faces.isEmpty, surface.faces.count <= 2_000_000,
                let other = MeshSectionReader(
                    SurfaceGeometryBuilder().make(surface: surface, uvs: [], texture: nil, mode: .solid))
            else { throw ModelRenderError(message: "Choose a saved Echo GLB with up to two million triangles.") }
            target = other
        }
        guard target.count > 0, reader.count > 0, target.count <= 2_000_000, reader.count <= 2_000_000 else {
            throw ModelRenderError(message: "Choose a mesh with up to two million triangles.")
        }
        faces.reserveCapacity(target.count)
        try target.forEachTriangle { a, b, c in
            faces.append(SurveyTriangle(a: a, b: b, c: c))
        }
        let tree = try SurveyTree(&faces, range: faces.indices)
        var vertices: [SCNVector3] = []
        var colours: [SIMD4<Float>] = []
        var area = 0.0
        var highlighted = 0.0
        vertices.reserveCapacity(reader.count * 3)
        colours.reserveCapacity(reader.count * 3)
        try reader.forEachTriangle { a, b, c in
            let face = SurveyTriangle(a: a, b: b, c: c)
            let n = face.normal
            let weight = simd_length(n)
            let marked: Bool
            let colour: SIMD4<Float>
            if let sun {
                marked = sun.y > 0 && simd_dot(n, sun) > 0 && !tree.blocked(face.centre, sun: sun, faces: faces)
                colour = marked ? SIMD4(1, 0.78, 0.16, 1) : SIMD4(0.14, 0.32, 0.62, 1)
            } else {
                marked = !tree.within(tolerance * tolerance, of: face.centre, faces: faces)
                colour = marked ? SIMD4(1, 0.24, 0.12, 1) : SIMD4(0.14, 0.74, 0.64, 1)
            }
            area += weight
            if marked { highlighted += weight }
            let shade = weight > 0 ? Float(0.55 + 0.45 * abs(simd_dot(n / weight, SIMD3(0.36, 0.48, 0.8)))) : 0.55
            let shaded = colour * SIMD4(shade, shade, shade, 1)
            for vertex in [a, b, c] {
                vertices.append(SCNVector3(vertex.x, vertex.y, vertex.z))
                colours.append(shaded)
            }
        }
        guard area.isFinite, area > 0 else { throw ModelRenderError(message: "Cannot measure this surface.") }
        let source = SCNGeometrySource(
            data: colours.withUnsafeBufferPointer { Data(buffer: $0) }, semantic: .color, vectorCount: vertices.count,
            usesFloatComponents: true, componentsPerVector: 4, bytesPerComponent: 4, dataOffset: 0, dataStride: 16)
        let element = SCNGeometryElement(indices: Array(0..<UInt32(vertices.count)), primitiveType: .triangles)
        let geometry = SCNGeometry(sources: [SCNGeometrySource(vertices: vertices), source], elements: [element])
        let material = SCNMaterial()
        material.diffuse.contents = NSColor.white
        material.lightingModel = .constant
        material.isDoubleSided = true
        geometry.materials = [material]
        return SurveyOverlay(geometry: geometry, fraction: highlighted / area)
    }
}
