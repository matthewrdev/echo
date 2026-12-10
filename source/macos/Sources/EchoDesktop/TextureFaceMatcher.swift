import EchoRendering
import Foundation

/// Texturing can reorder faces and split seam vertices, but preserves positions.
struct TextureFaceMatcher {
    func meshFaces(textured: Surface, mesh: Surface) throws -> [Int]? {
        guard textured.faces.count == mesh.faces.count else { return nil }
        var index: [TextureFaceKey: Int] = [:]
        var next = [Int](repeating: -1, count: mesh.faces.count)
        index.reserveCapacity(mesh.faces.count)
        // Reverse insertion consumes duplicate faces in source order without per-face arrays.
        for face in mesh.faces.indices.reversed() {
            if face.isMultiple(of: 65536) { try Task.checkCancellation() }
            guard let key = key(mesh, mesh.faces[face]) else { return nil }
            next[face] = index.updateValue(face, forKey: key) ?? -1
        }
        var result = [Int](repeating: 0, count: textured.faces.count)
        for (face, vertices) in textured.faces.enumerated() {
            if face.isMultiple(of: 65536) { try Task.checkCancellation() }
            guard let key = key(textured, vertices), let match = index[key], match >= 0 else { return nil }
            result[face] = match
            index[key] = next[match]
        }
        return result
    }

    private func key(_ surface: Surface, _ face: [Int]) -> TextureFaceKey? {
        guard face.count == 3, face.allSatisfy({ surface.vertices.indices.contains($0) }) else { return nil }
        guard var first = position(surface, face[0]), var second = position(surface, face[1]),
            var third = position(surface, face[2])
        else { return nil }
        if precedes(second, first) { swap(&first, &second) }
        if precedes(third, second) { swap(&second, &third) }
        if precedes(second, first) { swap(&first, &second) }
        return TextureFaceKey(first: first, second: second, third: third)
    }

    private func position(_ surface: Surface, _ vertex: Int) -> SIMD3<Double>? {
        let value = surface.vertices[vertex]
        guard value.count >= 3, value[0].isFinite, value[1].isFinite, value[2].isFinite else { return nil }
        return SIMD3(value[0], value[1], value[2])
    }

    private func precedes(_ first: SIMD3<Double>, _ second: SIMD3<Double>) -> Bool {
        if first.x != second.x { return first.x < second.x }
        if first.y != second.y { return first.y < second.y }
        return first.z < second.z
    }
}
