import Foundation

public struct ImageMetadataEntry: Identifiable, Sendable {
    public let key: String
    public let value: String
    public var id: String { key }
}
