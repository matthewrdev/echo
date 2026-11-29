import Foundation

struct TileManifest: Decodable {
    let version: Int
    let root: TileNode

    func validate() throws {
        var identifiers = Set<String>()
        func check(_ tile: TileNode, level: Int) throws {
            let validFile = tile.uri == tile.id + ".glb" && !tile.uri.contains("/") && !tile.uri.contains("\\")
            let validBounds =
                tile.bounds.count == 2
                && tile.bounds.allSatisfy({ $0.count == 3 && $0.allSatisfy(\.isFinite) })
                && zip(tile.bounds[0], tile.bounds[1]).allSatisfy({ $0 <= $1 })
            let validMetrics = tile.error.isFinite && tile.error >= 0 && tile.triangles >= 0
            let validTree = level <= 4 && tile.children.count <= 4 && identifiers.insert(tile.id).inserted
            guard validFile, validBounds, validMetrics, validTree
            else { throw CLIError(message: "Invalid saved LOD tile: \(tile.id).") }
            for child in tile.children { try check(child, level: level + 1) }
        }
        guard version == 1, root.id == "root" else {
            throw CLIError(message: "Unsupported saved LOD hierarchy.")
        }
        try check(root, level: 0)
    }
}
