import EchoGeometry
import Foundation

public struct MobileGeographicOrigin: GeographicCoordinate, Codable, Sendable {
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

    public func moved(latitude: Double, longitude: Double, altitude: Double?) -> Self {
        Self(
            latitude: latitude, longitude: longitude, altitude: altitude,
            altitudeDatum: altitudeDatum, uncertaintyMetres: uncertaintyMetres)
    }
}
