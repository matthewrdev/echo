import CryptoKit
import Foundation

public struct SavedDesktopReview: Identifiable, Hashable {
    public let review: DesktopReview
    public let directory: URL
    public let customName: String?
    public let isProjectBanner: Bool
    public var title: String {
        if let customName { return customName }
        if review.modelBytes > 0 { return "Textured model" }
        let stage = review.completedStages?.last ?? "alignment"
        return stage == "alignment" ? "Sparse reconstruction" : stage.capitalized + " result"
    }

    init(review: DesktopReview, directory: URL, customName: String? = nil, isProjectBanner: Bool = false) {
        self.review = review
        self.directory = directory
        self.customName = customName
        self.isProjectBanner = isProjectBanner
    }
    public var id: String { directory.lastPathComponent }
    public var savedDate: Date {
        if let date = review.createdUtc {
            let formatter = ISO8601DateFormatter()
            formatter.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
            if let value = formatter.date(from: date) { return value }
        }
        return
            (try? directory.appendingPathComponent("review.json").resourceValues(forKeys: [.contentModificationDateKey])
            .contentModificationDate) ?? .distantPast
    }
    public var performanceTraceURL: URL { directory.appendingPathComponent("performance-trace.json") }

    public var modelURL: URL { directory.appendingPathComponent("model.glb") }

    public static func == (lhs: Self, rhs: Self) -> Bool { lhs.id == rhs.id }
    public func hash(into hasher: inout Hasher) { hasher.combine(id) }

    public func photoURL(_ photo: DesktopPhoto) -> URL {
        let name = SHA256.hash(data: Data(photo.id.utf8)).map { String(format: "%02x", $0) }.joined()
        return directory.appendingPathComponent(name + ".jpg")
    }
}
