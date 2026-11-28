import CoreLocation
import Foundation

public struct PhotoViewCone {
    public func coordinates(location: PhotoLocation, length: Double) -> [CLLocationCoordinate2D] {
        guard let heading = location.heading else { return [] }
        let origin = CLLocationCoordinate2D(latitude: location.latitude, longitude: location.longitude)
        let angle = min(150, max(10, location.horizontalFieldOfView ?? 60)) / 2
        return [
            origin, destination(origin, bearing: heading - angle, distance: length),
            destination(origin, bearing: heading + angle, distance: length),
        ]
    }

    public init() {}

    private func destination(_ origin: CLLocationCoordinate2D, bearing: Double, distance: Double)
        -> CLLocationCoordinate2D
    {
        let latitude = origin.latitude * .pi / 180
        let longitude = origin.longitude * .pi / 180
        let direction = bearing * .pi / 180
        let arc = max(1, min(1000, distance)) / 6371008.8
        let lat = asin(sin(latitude) * cos(arc) + cos(latitude) * sin(arc) * cos(direction))
        let lon = longitude + atan2(sin(direction) * sin(arc) * cos(latitude), cos(arc) - sin(latitude) * sin(lat))
        return CLLocationCoordinate2D(
            latitude: lat * 180 / .pi,
            longitude: (lon * 180 / .pi + 540).truncatingRemainder(dividingBy: 360) - 180)
    }
}
