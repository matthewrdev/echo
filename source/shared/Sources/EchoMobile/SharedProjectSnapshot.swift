import Foundation

public struct SharedProjectSnapshot: Codable, Sendable {
    public let projectId: String
    public let revision: Int
    public let settings: [String: SharedSetting]
    public let outputs: [SharedOutput]
    public let polygons: [SharedPolygon]
    public let demNames: [String: String]
    public let imageSets: [String]
    public let imageIds: [String]
    public var track: PlannedTrack?
    public var trackVersion: String
}
