import Foundation

struct TerrainBounds: Codable {
    var west: Double
    var south: Double
    var east: Double
    var north: Double

    var isValid: Bool {
        let finite = [west, south, east, north].allSatisfy(\.isFinite)
        let longitudeValid = west >= -180 && east <= 180 && east > west && east - west < 0.5
        let latitudeValid = south > -85 && north < 85 && north > south && north - south < 0.5
        return finite && longitudeValid && latitudeValid
    }
}
