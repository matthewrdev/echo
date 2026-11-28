import Foundation

public struct QuickTransferPhoto: Identifiable, Hashable, Sendable {
    public let id: UInt32
    public let byteCount: Int
    public let capturedAt: Date?

    public var name: String { String(format: "DJI_%04d", id & 0xffff) }
    public var storage: String { id >> 30 == 0 ? "SD card" : "Internal storage" }

    public init(id: UInt32, byteCount: Int, capturedAt: Date?) {
        self.id = id
        self.byteCount = byteCount
        self.capturedAt = capturedAt
    }

    var originalPath: String { "/v1?file_index=\(id)&file_subtype=0&file_seg_subindex=0" }
}
