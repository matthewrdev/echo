import Foundation

public struct CaptureProcessingConfiguration: Codable, Equatable, Sendable {
    public var settings = PhoneProcessingSettings()
    public var subset = PhotoSubsetSettings()
    public var polygon: ProcessingPolygon?
    public init() {}

    private enum CodingKeys: String, CodingKey { case settings, polygon, subset }

    public init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        settings =
            try values.decodeIfPresent(PhoneProcessingSettings.self, forKey: .settings) ?? PhoneProcessingSettings()
        polygon = try values.decodeIfPresent(ProcessingPolygon.self, forKey: .polygon)
        subset = try values.decodeIfPresent(PhotoSubsetSettings.self, forKey: .subset) ?? PhotoSubsetSettings()
    }
}
