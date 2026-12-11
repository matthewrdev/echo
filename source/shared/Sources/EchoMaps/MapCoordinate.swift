import Foundation

public struct MapCoordinate: Codable, Equatable {
    public var latitude: Double
    public var longitude: Double

    public init(latitude: Double, longitude: Double) {
        self.latitude = latitude
        self.longitude = longitude
    }

    public func circle(radius: Double) -> [MapCoordinate] {
        (0..<64).map { index in
            let angle = Double(index) * .pi / 32
            let angular = radius / 6_378_137
            let latitude = self.latitude * .pi / 180
            let longitude = self.longitude * .pi / 180
            let resultLatitude = asin(sin(latitude) * cos(angular) + cos(latitude) * sin(angular) * cos(angle))
            let resultLongitude =
                longitude
                + atan2(sin(angle) * sin(angular) * cos(latitude), cos(angular) - sin(latitude) * sin(resultLatitude))
            return MapCoordinate(
                latitude: resultLatitude * 180 / .pi,
                longitude: (resultLongitude * 180 / .pi + 540).truncatingRemainder(dividingBy: 360) - 180)
        }
    }
}
