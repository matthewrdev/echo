import Foundation

public struct CaptureStorageSummary {
    public let photoCount: Int
    public let photoBytes: Int64
    public let processingCacheBytes: Int64
    public let runs: [RunStorageUsage]
    public var resultBytes: Int64 { runs.reduce(0) { $0 + $1.bytes } }
    public var intermediateBytes: Int64 { processingCacheBytes + runs.reduce(0) { $0 + $1.intermediateBytes } }
}
