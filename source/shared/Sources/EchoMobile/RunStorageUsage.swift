import Foundation

public struct RunStorageUsage: Identifiable {
    public let run: SavedDesktopReview
    public let bytes: Int64
    public let intermediateBytes: Int64
    public var id: String { run.id }
}
