import Foundation

struct VegetationMaskSuggestions {
    func load(run: RunData, root: URL) async throws -> [ExclusionRegion] {
        let task = Task.detached(priority: .userInitiated) {
            guard let file = CloudSemanticArtifactLocator().grid(run: run, root: root) else {
                throw CLIError(
                    message:
                        "This run has no dense cloud labels. Enable vegetation optimisation and process through Mesh.")
            }
            return try boxes(in: CloudSemanticGridReader().read(file))
        }
        return try await withTaskCancellationHandler(operation: { try await task.value }, onCancel: { task.cancel() })
    }

    func boxes(in grid: CloudSemanticGrid) throws -> [ExclusionRegion] {
        // Group 4 × 4 × 4 cells by clearing the two low bits of each packed axis.
        // One ambiguous or non-vegetation cell rejects the entire block.
        let lowBits: Int64 = (3 << 42) | (3 << 21) | 3
        var support: [Int64: Int] = [:]
        for index in grid.keys.indices {
            if index.isMultiple(of: 65536) { try Task.checkCancellation() }
            let key = grid.keys[index] & ~lowBits
            guard support[key] != -1 else { continue }
            if grid.label(index) == .vegetation {
                support[key, default: 0] += 1
            } else {
                support[key] = -1
            }
        }

        let strongest = support.filter { $0.value >= 4 }.sorted {
            $0.value == $1.value ? $0.key < $1.key : $0.value > $1.value
        }.prefix(16)
        return strongest.compactMap { block in
            func centre(_ shift: Int) -> Double {
                let coordinate = ((block.key >> shift) & 0x1F_FFFF) - 0x10_0000
                return Double(coordinate + 2) * grid.cellSize
            }
            var box = ExclusionRegion()
            box.mode = .exclude
            box.centreX = centre(42)
            box.centreY = centre(21)
            box.centreZ = centre(0)
            box.width = grid.cellSize * 4
            box.height = box.width
            box.depth = box.width
            return box.isValid ? box : nil
        }
    }
}
