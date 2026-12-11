import Foundation

public struct CaptureQualityResult: Identifiable, Sendable {
    public var id: URL { url }
    public let url: URL
    public let sharpness: Double
    public let darkFraction: Double
    public let brightFraction: Double
    public let fingerprint: UInt64
    public var duplicateOf: URL?
    public var failure: String?

    public var flags: [String] {
        if let failure { return [failure] }
        var result: [String] = []
        if sharpness < 60 { result.append("Possible blur / low detail") }
        if darkFraction > 0.35 { result.append("Dark clipping") }
        if brightFraction > 0.35 { result.append("Bright clipping") }
        if duplicateOf != nil { result.append("Similar photograph") }
        return result
    }
}
