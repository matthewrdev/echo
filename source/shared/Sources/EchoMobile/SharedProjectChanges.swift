import Foundation

public struct SharedProjectChanges: Codable, Sendable {
    public let projectId: String
    public let revision: Int
    public var settings: [String: SharedSetting]?
    public var outputs: [SharedOutput] = []
    public var newPolygons: [SharedPolygon] = []
    public var expectedTrackVersion: String?
    public var track: PlannedTrack?
    public var isEmpty: Bool {
        expectedTrackVersion == nil && settings == nil && outputs.isEmpty && newPolygons.isEmpty
    }
}
