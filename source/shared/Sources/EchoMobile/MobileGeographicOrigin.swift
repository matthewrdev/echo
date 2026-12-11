import Foundation

public struct MobileGeographicOrigin: Codable, Sendable {
    public let latitude: Double
    public let longitude: Double
    public let altitude: Double?
    public let altitudeDatum: String
    public let uncertaintyMetres: Double

    public init(
        latitude: Double, longitude: Double, altitude: Double?, altitudeDatum: String, uncertaintyMetres: Double
    ) {
        self.latitude = latitude
        self.longitude = longitude
        self.altitude = altitude
        self.altitudeDatum = altitudeDatum
        self.uncertaintyMetres = uncertaintyMetres
    }
}
