import Foundation

public enum PhotoSubsetSelector {
    public static func evenlySpaced(_ photos: [URL], count: Int) -> [URL] {
        let count = min(photos.count, max(0, count))
        guard count > 0 else { return [] }
        guard count > 1 else { return [photos[0]] }
        return (0..<count).map { photos[Int((Double($0) * Double(photos.count - 1) / Double(count - 1)).rounded())] }
    }

    public static func retainMinimum(_ kept: [URL], from photos: [URL]) -> [URL] {
        var selected = Set(kept)
        for photo in photos where selected.count < min(3, photos.count) { selected.insert(photo) }
        return photos.filter { selected.contains($0) }
    }
}
