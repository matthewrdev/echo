import Foundation
import ImageIO

public struct QuickTransferPhotoLocation: Equatable, Sendable {
    public let latitude: Double
    public let longitude: Double

    public init(latitude: Double, longitude: Double) {
        self.latitude = latitude
        self.longitude = longitude
    }

    public static func read(_ data: Data) -> QuickTransferPhotoLocation? {
        let source = CGImageSourceCreateIncremental(nil)
        CGImageSourceUpdateData(source, data as CFData, false)
        guard let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [String: Any],
            let gps = properties[kCGImagePropertyGPSDictionary as String] as? [String: Any],
            let latitude = gps[kCGImagePropertyGPSLatitude as String] as? Double,
            let longitude = gps[kCGImagePropertyGPSLongitude as String] as? Double,
            let latitudeRef = gps[kCGImagePropertyGPSLatitudeRef as String] as? String,
            let longitudeRef = gps[kCGImagePropertyGPSLongitudeRef as String] as? String,
            ["N", "S"].contains(latitudeRef), ["E", "W"].contains(longitudeRef),
            latitude.isFinite, longitude.isFinite, (0...90).contains(latitude), (0...180).contains(longitude)
        else { return nil }
        return QuickTransferPhotoLocation(
            latitude: latitudeRef == "S" ? -latitude : latitude,
            longitude: longitudeRef == "W" ? -longitude : longitude)
    }

    public func distance(to other: QuickTransferPhotoLocation) -> Double {
        let radians = Double.pi / 180
        let latitudeDelta = (other.latitude - latitude) * radians
        let longitudeDelta = (other.longitude - longitude) * radians
        let haversine =
            pow(sin(latitudeDelta / 2), 2)
            + cos(latitude * radians) * cos(other.latitude * radians) * pow(sin(longitudeDelta / 2), 2)
        return 6_371_000 * 2 * asin(sqrt(min(1, max(0, haversine))))
    }
}
