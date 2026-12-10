import SceneKit

/// Draws each labelled dense-cloud cell as a coloured point at its centre.
struct CloudSemanticGeometryBuilder {
    func make(_ grid: CloudSemanticGrid, limit: Int) throws -> CloudSemanticPreview {
        let total = grid.keys.count
        var counts: [SemanticLabel: Int] = [:]
        var labels = [SemanticLabel](repeating: .unknown, count: total)
        for index in 0..<total {
            if index.isMultiple(of: 65536) { try Task.checkCancellation() }
            labels[index] = grid.label(index)
            counts[labels[index], default: 0] += 1
        }
        let budget = max(0, min(total, limit))
        var packed = Data(count: budget * 16)
        try packed.withUnsafeMutableBytes { destination in
            for sample in 0..<budget {
                if sample.isMultiple(of: 65536) { try Task.checkCancellation() }
                // One midpoint from every equal interval spans the whole grid.
                let index = Int((Int64(sample) * 2 + 1) * Int64(total) / (Int64(budget) * 2))
                let centre = grid.centre(index)
                let colour = labels[index].colour
                let output = sample * 16
                destination.storeBytes(of: centre.x, toByteOffset: output, as: Float.self)
                destination.storeBytes(of: centre.y, toByteOffset: output + 4, as: Float.self)
                destination.storeBytes(of: centre.z, toByteOffset: output + 8, as: Float.self)
                destination[output + 12] = colour.x
                destination[output + 13] = colour.y
                destination[output + 14] = colour.z
                destination[output + 15] = 255
            }
        }
        let positions = SCNGeometrySource(
            data: packed, semantic: .vertex, vectorCount: budget,
            usesFloatComponents: true, componentsPerVector: 3, bytesPerComponent: 4, dataOffset: 0, dataStride: 16)
        let colours = SCNGeometrySource(
            data: packed, semantic: .color, vectorCount: budget,
            usesFloatComponents: false, componentsPerVector: 4, bytesPerComponent: 1, dataOffset: 12, dataStride: 16)
        let element = SCNGeometryElement(data: nil, primitiveType: .point, primitiveCount: budget, bytesPerIndex: 4)
        element.pointSize = 3
        element.minimumPointScreenSpaceRadius = 0.8
        element.maximumPointScreenSpaceRadius = 4
        let geometry = SCNGeometry(sources: [positions, colours], elements: [element])
        geometry.shaderModifiers = [.geometry: "_geometry.color /= 255.0;"]
        geometry.firstMaterial?.lightingModel = .constant
        return CloudSemanticPreview(geometry: geometry, displayed: budget, labelCounts: counts)
    }
}
