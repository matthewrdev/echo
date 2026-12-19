import Foundation

public struct FieldCheck: Sendable, Encodable {
    public let recommendations: [CaptureRecommendation]
    public let references: [URL]
    public let uncheckedCount: Int
    public let matchedCount: Int
    public let registeredCount: Int
    public let similarCount: Int
    public let weakPointCount: Int
    public let supportCount: Int
    public let recaptureTargets: [RecaptureTarget]

    public init(results: [CaptureQualityResult], review: DesktopReview?, hashes: [URL: String] = [:]) {
        var local: [String: URL] = [:]
        var scores: [URL: Int] = [:]
        for result in results where result.failure == nil {
            let hash = hashes[result.url] ?? String(result.url.deletingPathExtension().lastPathComponent.suffix(64))
            local[hash] = result.url
            if result.sharpness < 60 || result.darkFraction > 0.35 || result.brightFraction > 0.35 {
                scores[result.url] = 1
            }
        }

        similarCount = results.filter { $0.duplicateOf != nil }.count
        var actions = CaptureRecommendations.photos(results)
        let photos = review?.photos.filter { local[$0.hash] != nil } ?? []
        matchedCount = Set(photos.map(\.hash)).count
        uncheckedCount = results.count - matchedCount
        registeredCount = photos.filter(\.placed).count
        let urls = Dictionary(
            photos.compactMap { photo in local[photo.hash].map { (photo.id, $0) } },
            uniquingKeysWith: { first, _ in first })
        var weak: [PhotoSupportSample] = []
        var supported = 0
        if let review, !photos.isEmpty {
            let samples = PhotoSupportSample.samples(in: review)
            let issues = CaptureRecommendations.reconstruction(review, samples: samples)
            actions += issues.filter { $0.id != "viewpoints" }
            for issue in issues {
                for id in issue.photoIDs {
                    if let url = urls[id] { scores[url, default: 0] += 1 }
                }
            }
            for sample in samples where sample.photoIDs.count >= 2 {
                guard sample.photoIDs.contains(where: { urls[$0] != nil }) else { continue }
                supported += 1
                if sample.angleDegrees < 15 {
                    weak.append(sample)
                    for id in sample.photoIDs {
                        if let url = urls[id] { scores[url, default: 0] += 1 }
                    }
                }
            }
        }
        supportCount = supported
        weakPointCount = weak.count
        recaptureTargets = review.map { RecaptureTarget.clusters(weak, review: $0, urls: urls) } ?? []
        if !weak.isEmpty {
            actions.append(
                CaptureRecommendation(
                    id: "viewpoints", title: "Improve viewing angles",
                    action:
                        "Compare the low-angle samples with their reference photos. Check that additional views show the same details from a different angle."
                ))
        }
        recommendations = actions
        references = scores.keys.sorted { first, second in
            if scores[first] == scores[second] { return first.lastPathComponent < second.lastPathComponent }
            return scores[first, default: 0] > scores[second, default: 0]
        }
    }
}
