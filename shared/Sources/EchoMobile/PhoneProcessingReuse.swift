import Foundation

public struct PhoneProcessingReuse: Codable, Sendable, Equatable {
    public let featurePhotos: Int
    public let matchedPairs: Int
    public let depthMaps: Int
    public let alignment: String
}
