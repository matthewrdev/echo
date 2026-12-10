import EchoRendering
import Foundation

/// Gives every mesh triangle a semantic class. The mesh's saved vegetation flags are
/// authoritative; the dense-cloud labels at each triangle's centre name the rest.
/// Cloud vegetation the mesh did not accept is shown as mixed.
struct MeshSemanticLabeller {
    func labels(surface: Surface, lookup: CloudSemanticLookup?, vegetation: [Bool]?) throws -> [SemanticLabel] {
        if let vegetation, vegetation.count != surface.faces.count {
            throw CLIError(message: "Mesh vegetation labels do not match its triangles.")
        }
        var result = [SemanticLabel](repeating: .unknown, count: surface.faces.count)
        for (index, face) in surface.faces.enumerated() {
            if index.isMultiple(of: 65536) { try Task.checkCancellation() }
            if vegetation?[index] == true {
                result[index] = .vegetation
                continue
            }
            guard let lookup, face.count == 3 else { continue }
            var centre = SIMD3<Double>.zero
            for vertex in face {
                let position = surface.vertices[vertex]
                centre += SIMD3(position[0], position[1], position[2])
            }
            let label = lookup.label(at: centre / 3)
            result[index] = label == .vegetation && vegetation != nil ? .mixed : label
        }
        return result
    }
}
