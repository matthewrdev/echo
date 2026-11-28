import Foundation

public enum PhotoBudgetSelector {
    public static func select(_ photos: [URL], budget: Int) -> [URL] {
        guard budget > 0 else { return [] }
        guard budget < photos.count else { return photos }
        return select(photos.map { PhotoSamplingCandidate(url: $0, location: PhotoLocation.read($0)) }, budget: budget)
    }

    /// A progressive coverage order makes higher budgets supersets of lower ones.
    /// Return chronological order so matching windows still join neighbouring views.
    public static func select(_ candidates: [PhotoSamplingCandidate], budget: Int) -> [URL] {
        let count = min(candidates.count, max(0, budget))
        guard count > 0 else { return [] }
        guard count < candidates.count else { return candidates.map(\.url) }
        let located = candidates.indices.filter { reliable(candidates[$0].location) }
        let locatedSet = Set(located)
        let unknown = candidates.indices.filter { !locatedSet.contains($0) }
        let spatial = rank(located, limit: count) { distance(candidates[$0].location!, candidates[$1].location!) }
        let temporal = rank(unknown, limit: count) { Double(abs($0 - $1)) }
        var selected = Set<Int>()
        var spatialIndex = 0
        var temporalIndex = 0
        while selected.count < count {
            // Proportional, budget-independent interleaving retains unlocated photos.
            let spatialFraction =
                spatialIndex < spatial.count ? Double(spatialIndex + 1) / Double(located.count) : .infinity
            let temporalFraction =
                temporalIndex < temporal.count ? Double(temporalIndex + 1) / Double(unknown.count) : .infinity
            if spatialFraction <= temporalFraction {
                selected.insert(spatial[spatialIndex])
                spatialIndex += 1
            } else {
                selected.insert(temporal[temporalIndex])
                temporalIndex += 1
            }
        }
        return candidates.indices.filter { selected.contains($0) }.map { candidates[$0].url }
    }

    private static func reliable(_ pose: PhotoLocation?) -> Bool {
        guard let pose, pose.latitude.isFinite, pose.longitude.isFinite,
            abs(pose.latitude) <= 85, abs(pose.longitude) <= 180
        else { return false }
        return pose.accuracy.map { $0.isFinite && (0...100).contains($0) } ?? true
    }

    private static func rank(_ indices: [Int], limit: Int, distance: (Int, Int) -> Double) -> [Int] {
        guard let first = indices.first else { return [] }
        var selected: [Int] = []
        var distances = Dictionary(uniqueKeysWithValues: indices.map { ($0, Double.infinity) })
        var next = first
        for _ in 0..<min(limit, indices.count) {
            selected.append(next)
            distances.removeValue(forKey: next)
            for index in indices where distances[index] != nil {
                distances[index] = min(distances[index]!, distance(index, next))
            }
            // Stable ties choose the earliest capture, independently of the budget.
            next =
                indices.filter { distances[$0] != nil }.max {
                    let a = distances[$0]!
                    let b = distances[$1]!
                    return a == b ? $0 > $1 : a < b
                } ?? first
        }
        return selected
    }

    private static func distance(_ a: PhotoLocation, _ b: PhotoLocation) -> Double {
        let latitude = (a.latitude - b.latitude) * .pi / 180
        let longitude = (a.longitude - b.longitude) * .pi / 180
        let haversine =
            pow(sin(latitude / 2), 2)
            + cos(a.latitude * .pi / 180) * cos(b.latitude * .pi / 180) * pow(sin(longitude / 2), 2)
        let ground = 6_378_137 * 2 * asin(sqrt(min(1, max(0, haversine))))
        let altitude: Double
        if let first = a.altitude, let second = b.altitude, first.isFinite, second.isFinite {
            altitude = abs(first - second)
        } else {
            altitude = 0
        }
        var angle = 0.0
        if let first = a.heading, let second = b.heading, first.isFinite, second.isFinite {
            angle += 2 * (1 - cos((first - second) * .pi / 180))
        }
        if let first = a.pitch, let second = b.pitch, first.isFinite, second.isFinite {
            angle += 2 * (1 - cos((first - second) * .pi / 180))
        }
        // At the same position, prefer distinct views. Five metres is the direction scale.
        return sqrt(ground * ground + altitude * altitude + 25 * angle)
    }
}
