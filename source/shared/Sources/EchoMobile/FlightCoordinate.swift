import Foundation

public struct FlightCoordinate: Codable, Sendable, Equatable {
    public let latitude: Double
    public let longitude: Double
    public let altitude: Double?
    public init(latitude: Double, longitude: Double, altitude: Double? = nil) {
        self.latitude = latitude
        self.longitude = longitude
        self.altitude = altitude
    }
    public var valid: Bool {
        latitude.isFinite && abs(latitude) <= 90 && longitude.isFinite && abs(longitude) <= 180
            && altitude?.isFinite != false
    }
}
