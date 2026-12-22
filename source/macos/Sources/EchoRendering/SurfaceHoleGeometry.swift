import SceneKit
import simd

enum SurfaceHoleGeometry {
    static func make(surface: Surface, holes: [SurfaceHole]) -> SCNGeometry {
        var masks = [UInt8](repeating: 0, count: surface.faces.count)
        for hole in holes {
            for edge in hole.edges { masks[edge / 3] |= 1 << (edge % 3) }
        }
        let light = simd_normalize(SIMD3<Double>(0.35, 0.55, 0.75))
        var vertices: [SCNVector3] = []
        var colours: [SIMD4<Float>] = []
        vertices.reserveCapacity(surface.faces.count * 3)
        colours.reserveCapacity(surface.faces.count * 3)
        for (index, face) in surface.faces.enumerated() {
            let a = surface.vertices[face[0]]
            let b = surface.vertices[face[1]]
            let c = surface.vertices[face[2]]
            let normal = simd_cross(
                SIMD3(b[0] - a[0], b[1] - a[1], b[2] - a[2]),
                SIMD3(c[0] - a[0], c[1] - a[1], c[2] - a[2]))
            let length = simd_length(normal)
            let shade = length > 0 ? Float(abs(simd_dot(normal / length, light))) : 0
            for corner in 0..<3 {
                let point = surface.vertices[face[corner]]
                vertices.append(SCNVector3(point[0], point[1], point[2]))
                // A rim channel interpolates from zero on that edge to one at
                // the opposite corner. All other channels stay at one.
                var distances = SIMD3<Float>(repeating: 1)
                for edge in 0..<3 where masks[index] & (1 << edge) != 0 {
                    if corner != (edge + 2) % 3 { distances[edge] = 0 }
                }
                colours.append(SIMD4(distances, shade))
            }
        }
        let geometry = SurfaceGeometryBuilder.colouredTriangles(vertices: vertices, colours: colours)
        // Draw only inside existing faces. Sections, picking and depth testing
        // still use one triangle element with the original face order.
        geometry.shaderModifiers = [
            .geometry: """
            #pragma varyings
            float3 echoRim;
            #pragma body
            out.echoRim = _geometry.color.rgb;
            float shade = 0.065 + 0.245 * _geometry.color.a;
            _geometry.color = float4(shade * float3(0.75, 0.89, 1.0), 1.0);
            """,
            .fragment: """
            #pragma opaque
            #pragma body
            float3 pixels = in.echoRim / max(fwidth(in.echoRim), float3(0.000001));
            float distanceToRim = min(pixels.x, min(pixels.y, pixels.z));
            float line = 1.0 - smoothstep(2.0, 3.5, distanceToRim);
            float glow = 0.38 * (1.0 - smoothstep(0.0, 8.0, distanceToRim));
            _output.color.rgb = mix(_output.color.rgb, float3(1.0, 0.16, 0.015), max(line, glow));
            """,
        ]
        return geometry
    }
}
