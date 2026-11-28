import Foundation

public struct CaptureProcessingConfiguration: Codable, Equatable, Sendable {
    public var settings = PhoneProcessingSettings()
    public var polygon: ProcessingPolygon?
    public init() {}
}
