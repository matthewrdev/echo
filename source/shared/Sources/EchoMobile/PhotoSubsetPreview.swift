import Foundation

public struct PhotoSubsetPreview: Sendable {
    public let selected: [URL]
    public let total: Int
    public let similarRemoved: Int
    public let explanation: String

    public init(selected: [URL], total: Int, similarRemoved: Int, explanation: String) {
        self.selected = selected
        self.total = total
        self.similarRemoved = similarRemoved
        self.explanation = explanation
    }
}
