import simd

struct TileSelection {
    func select(
        root: TileNode, level: Int, camera: SIMD3<Double>, pixelsPerUnit: Double,
        orthographic: Bool, targetPixels: Double, available: Set<String>
    ) -> TileCut {
        var cut = TileCut()
        func visit(_ tile: TileNode, depth: Int) {
            cut.retained.insert(tile.id)
            let distance = max(0.001, simd_length(camera - tile.centre) - tile.radius)
            let projectedError = tile.error * pixelsPerUnit / (orthographic ? 1 : distance)
            let refine = !tile.children.isEmpty && (level >= 0 ? depth < level : projectedError > targetPixels)
            if refine {
                let missing = tile.children.filter { !available.contains($0.id) }
                cut.retained.formUnion(tile.children.map(\.id))
                if missing.isEmpty {
                    for child in tile.children { visit(child, depth: depth + 1) }
                    return
                }
                cut.requested.append(contentsOf: missing)
            }
            // Keep the complete parent until every replacement child is ready.
            cut.visible.append(tile)
        }
        visit(root, depth: 0)
        return cut
    }
}
