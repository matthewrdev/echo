import Foundation

public struct CaptureProcessingConfiguration: Codable, Equatable, Sendable {
    public var settings = PhoneProcessingSettings()
    public var subset = PhotoSubsetSettings()
    public var polygon: ProcessingPolygon?
    public init() {}
}
