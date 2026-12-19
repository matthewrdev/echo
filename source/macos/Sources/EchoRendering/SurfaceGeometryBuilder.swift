import AppKit
import EchoDensity
import SceneKit
import simd

package struct SurfaceGeometryBuilder {
    package init() {}

    package func make(
        surface: Surface, uvs: [[Double]], texture: NSImage?, mode: MeshViewMode, density: TexelDensity? = nil,
        densityScale: TexelDensityScale = .absolute
    ) -> SCNGeometry {
        if mode == .inclination {
            let colours = surface.faces.map { face -> SIMD3<Float> in
                let a = position(surface.vertices[face[0]])
                let b = position(surface.vertices[face[1]])
                let c = position(surface.vertices[face[2]])
                return SurfaceInclination.colour(normal: simd_cross(b - a, c - a))
            }
            return faceColourGeometry(surface: surface, colours: colours)
        }
        if mode == .normals { return normalGeometry(surface) }

        if mode == .density, let density = density ?? TexelDensity(surface: surface, uvs: uvs, texture: texture) {
            return faceColourGeometry(
                surface: surface, colours: density.perFace.map(densityScale.colour), shade: false)
        }

        let vertices = surface.vertices.map { SCNVector3($0[0], $0[1], $0[2]) }
        var sources = [SCNGeometrySource(vertices: vertices)]
        if uvs.count == vertices.count {
            // Saved atlas and GLB coordinates start at the top-left, as do SceneKit image textures.
            sources.append(SCNGeometrySource(textureCoordinates: uvs.map { CGPoint(x: $0[0], y: $0[1]) }))
        }
        let indices = surface.faces.flatMap { $0.map(UInt32.init) }
        let element = SCNGeometryElement(indices: indices, primitiveType: .triangles)
        let geometry = SCNGeometry(sources: sources, elements: [element])
        let material = SCNMaterial()
        material.diffuse.contents =
            mode == .textured
            ? texture ?? NSColor(calibratedWhite: 0.72, alpha: 1)
            : mode == .wireframe ? NSColor.systemTeal : NSColor(calibratedWhite: 0.72, alpha: 1)
        material.diffuse.magnificationFilter = .linear
        material.diffuse.minificationFilter = .linear
        material.diffuse.mipFilter = .linear
        material.isDoubleSided = true
        material.fillMode = mode == .wireframe ? .lines : .fill
        material.lightingModel = .constant
        geometry.materials = [material]
        return geometry
    }

    /// Flat per-face colours with fixed directional shading, so labels stay readable
    /// while the surface keeps its form under SceneKit's constant lighting.
    package func faceColourGeometry(surface: Surface, colours: [SIMD3<Float>], shade: Bool = true) -> SCNGeometry {
        let light = simd_normalize(SIMD3<Double>(0.35, 0.55, 0.75))
        var vertices: [SCNVector3] = []
        var shaded: [SIMD4<Float>] = []
        vertices.reserveCapacity(surface.faces.count * 3)
        shaded.reserveCapacity(surface.faces.count * 3)
        for (index, face) in surface.faces.enumerated() {
            let a = position(surface.vertices[face[0]])
            let b = position(surface.vertices[face[1]])
            let c = position(surface.vertices[face[2]])
            let cross = simd_cross(b - a, c - a)
            let length = simd_length(cross)
            let facing = length.isFinite && length > 0 ? abs(simd_dot(cross / length, light)) : 0.5
            let base = index < colours.count ? colours[index] : SIMD3<Float>(repeating: 0.72)
            let colour = shade ? base * Float(0.45 + 0.55 * facing) : base
            for vertex in [a, b, c] {
                vertices.append(SCNVector3(vertex.x, vertex.y, vertex.z))
                shaded.append(SIMD4(colour, 1))
            }
        }
        let colorSource = SCNGeometrySource(
            data: shaded.withUnsafeBufferPointer { Data(buffer: $0) },
            semantic: .color, vectorCount: shaded.count, usesFloatComponents: true,
            componentsPerVector: 4, bytesPerComponent: MemoryLayout<Float>.size,
            dataOffset: 0, dataStride: MemoryLayout<SIMD4<Float>>.stride)
        let element = SCNGeometryElement(indices: Array(0..<UInt32(vertices.count)), primitiveType: .triangles)
        let geometry = SCNGeometry(sources: [SCNGeometrySource(vertices: vertices), colorSource], elements: [element])
        let material = SCNMaterial()
        material.diffuse.contents = NSColor.white
        material.isDoubleSided = true
        material.lightingModel = .constant
        geometry.materials = [material]
        return geometry
    }

    private func normalGeometry(_ surface: Surface) -> SCNGeometry {
        var vertices: [SCNVector3] = []
        var colors: [SIMD4<Float>] = []
        vertices.reserveCapacity(surface.faces.count * 3)
        colors.reserveCapacity(surface.faces.count * 3)
        for face in surface.faces {
            let a = position(surface.vertices[face[0]])
            let b = position(surface.vertices[face[1]])
            let c = position(surface.vertices[face[2]])
            let cross = simd_cross(b - a, c - a)
            let length = simd_length(cross)
            // Keep each face separate so averaging cannot hide reversed winding or sharp edges.
            // A degenerate triangle has no direction and receives neutral grey.
            let normal = length.isFinite && length > 0 ? cross / length : SIMD3<Double>.zero
            let color = SIMD4<Float>(
                Float(normal.x * 0.5 + 0.5), Float(normal.y * 0.5 + 0.5), Float(normal.z * 0.5 + 0.5), 1)
            for vertex in [a, b, c] {
                vertices.append(SCNVector3(vertex.x, vertex.y, vertex.z))
                colors.append(color)
            }
        }
        let colorSource = SCNGeometrySource(
            data: colors.withUnsafeBufferPointer { Data(buffer: $0) },
            semantic: .color, vectorCount: colors.count, usesFloatComponents: true,
            componentsPerVector: 4, bytesPerComponent: MemoryLayout<Float>.size,
            dataOffset: 0, dataStride: MemoryLayout<SIMD4<Float>>.stride)
        let element = SCNGeometryElement(indices: Array(0..<UInt32(vertices.count)), primitiveType: .triangles)
        let geometry = SCNGeometry(sources: [SCNGeometrySource(vertices: vertices), colorSource], elements: [element])
        let material = SCNMaterial()
        material.diffuse.contents = NSColor.white
        material.isDoubleSided = true
        material.lightingModel = .constant
        geometry.materials = [material]
        return geometry
    }

    private func position(_ values: [Double]) -> SIMD3<Double> {
        SIMD3(values[0], values[1], values[2])
    }
}
