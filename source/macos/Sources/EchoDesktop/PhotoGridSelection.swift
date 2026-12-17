struct PhotoGridSelection {
    private(set) var anchor: PhotoTileIdentifier?
    private(set) var focus: PhotoTileIdentifier?
    private(set) var ids: Set<String> = []

    mutating func select(_ tile: PhotoTileIdentifier) {
        anchor = tile
        focus = tile
        ids = [tile.photoID]
    }

    mutating func extend(to tile: PhotoTileIdentifier, in order: [PhotoTileIdentifier]) {
        guard let anchor, let start = order.firstIndex(of: anchor), let end = order.firstIndex(of: tile) else {
            select(tile)
            return
        }
        focus = tile
        ids = Set(order[min(start, end)...max(start, end)].map(\.photoID))
    }

    mutating func toggle(_ tile: PhotoTileIdentifier, in order: [PhotoTileIdentifier]) {
        if !ids.insert(tile.photoID).inserted {
            ids.remove(tile.photoID)
            focus = order.last { ids.contains($0.photoID) }
        } else {
            focus = tile
        }
        anchor = focus
    }
}
