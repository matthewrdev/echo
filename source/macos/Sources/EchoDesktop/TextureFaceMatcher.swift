import EchoRendering
import Foundation

/// Maps textured-mesh faces back to the mesh stage's faces. Texturing reorders faces
/// chart by chart and splits vertices at seams but keeps every position, so each
/// face is found again by its quantised centroid.
struct TextureFaceMatcher {
    private let quantum = 1e-4

    func meshFaces(textured: Surface, mesh: Surface) throws -> [Int]? {
        guard textured.faces.count == mesh.faces.count else { return nil }
        var index: [TextureFaceKey: Int] = [:]
        index.reserveCapacity(mesh.faces.count)
        for (face, vertices) in mesh.faces.enumerated() {
            if face.isMultiple(of: 65536) { try Task.checkCancellation() }
            guard let key = key(mesh, vertices) else { return nil }
            index[key] = face
        }
        var result = [Int](repeating: 0, count: textured.faces.count)
        for (face, vertices) in textured.faces.enumerated() {
            if face.isMultiple(of: 65536) { try Task.checkCancellation() }
            guard let key = key(textured, vertices), let match = index[key] else { return nil }
            result[face] = match
        }
        return result
    }

    private func key(_ surface: Surface, _ face: [Int]) -> TextureFaceKey? {
        guard face.count == 3, face.allSatisfy({ surface.vertices.indices.contains($0) }) else { return nil }
        var centre = SIMD3<Double>.zero
        for vertex in face {
            let position = surface.vertices[vertex]
            centre += SIMD3(position[0], position[1], position[2])
        }
        centre /= 3 * quantum
        return TextureFaceKey(
            x: Int64(centre.x.rounded()), y: Int64(centre.y.rounded()), z: Int64(centre.z.rounded()))
    }
}
