public struct PhotoSubsetSettings: Codable, Equatable, Sendable {
    public var method = PhotoSubsetMethod.coverage
    public var targetCount = 40
    public var likeness = PhotoLikenessOptions()

    public init() {}
}
