import Foundation

struct ReconstructionPreflight {
    let photos: [Photo]
    let depthBytes: Int64
    let settings: ProcessingSettings
    let warnings: [String]
    let recommendation: ProcessingQualityPreset

    init(project: ProjectData, memory: UInt64, available: Int64?) {
        let photos = project.images.filter { $0.enabled && !$0.isDiscarded }
        self.photos = photos
        settings = project.settings
        let width = max(1, project.settings.depthWidth)
        // DepthMap stores one Float each for depth and confidence.
        let bytes = photos.reduce(0.0) { total, photo in
            guard photo.width > 0, photo.height > 0 else { return total }
            let scaledWidth = Double(min(photo.width, width))
            return total + scaledWidth * (Double(photo.height) * scaledWidth / Double(photo.width)).rounded(.up) * 8
        }
        depthBytes = Int64(min(bytes, Double(Int64.max).nextDown))
        var issues: [String] = []
        let unknown = photos.filter { $0.width <= 0 || $0.height <= 0 || $0.focalPixels <= 0 }
        if !unknown.isEmpty {
            issues.append("Check dimensions and focal length for \(unknown.count) photographs before alignment.")
        }
        let hashes = photos.compactMap(\.sourceHash).filter { !$0.isEmpty }
        let duplicates = hashes.count - Set(hashes).count
        if duplicates > 0 {
            issues.append("Review \(duplicates) exact duplicates. Repeated files add no new viewpoints.")
        }
        if project.settings.matchAllPairs && photos.count > 100 {
            let pairs = photos.count * (photos.count - 1) / 2
            issues.append(
                "Exhaustive matching compares \(pairs.formatted()) pairs. Try Smart linking for a first pass.")
        }
        if let available, depthBytes > available {
            issues.append("The depth estimate alone exceeds free space. Free storage or reduce depth width.")
        }
        warnings = issues
        let smallSources = photos.filter { $0.width <= 1024 }.count > photos.count / 2
        let limitedSpace = available.map { bytes * 2 > Double($0) } ?? false
        let memoryBudget = project.settings.processingMemoryBudgetMb
        let limitedMemory = memory < 32 * 1_073_741_824 || (memoryBudget > 0 && memoryBudget < 16_384)
        recommendation = smallSources || limitedSpace || limitedMemory || photos.count >= 500 ? .fast : .balanced
    }

    func comparable(_ past: ProjectData) -> Bool {
        let previous = past.images.filter { $0.enabled && !$0.isDiscarded }
        guard !photos.isEmpty, previous.count == photos.count else { return false }
        let encoder = JSONEncoder()
        encoder.outputFormatting = .sortedKeys
        guard let current = try? encoder.encode(settings), current == (try? encoder.encode(past.settings)) else {
            return false
        }
        return zip(photos, previous).allSatisfy { $0.id == $1.id && $0.sourceHash == $1.sourceHash }
    }
}
