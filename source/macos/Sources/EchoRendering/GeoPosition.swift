import EchoGeometry
import Foundation

package struct GeoPosition: GeographicCoordinate, Codable {
    package init(
        latitude: Double, longitude: Double, altitude: Double? = nil, altitudeDatum: String? = nil,
        uncertaintyMetres: Double? = nil
    ) {
        self.latitude = latitude
        self.longitude = longitude
        self.altitude = altitude
        self.altitudeDatum = altitudeDatum
        self.uncertaintyMetres = uncertaintyMetres
    }

    package var latitude: Double
    package var longitude: Double
    package var altitude: Double?
    package var altitudeDatum: String?
    package var uncertaintyMetres: Double?

    package func moved(latitude: Double, longitude: Double, altitude: Double?) -> Self {
        Self(
            latitude: latitude, longitude: longitude, altitude: altitude,
            altitudeDatum: altitudeDatum, uncertaintyMetres: uncertaintyMetres)
    }
}
