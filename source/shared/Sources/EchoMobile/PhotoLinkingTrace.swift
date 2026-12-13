public struct PhotoLinkingTrace: Codable, Sendable {
    public let mode: String
    public let photos: [String: String]
    public let pairs: [PhotoLink]
    public let sequenceWindow: Int
    public let gpsNeighbours: Int
    public let overlappingViews: Int
}
