import Foundation
import ImageIO

public struct PhotoLocation: Sendable, Equatable {
    public let pitch: Double?
    public let roll: Double?
    public let verticalFieldOfView: Double?
    public let altitude: Double?
    public let latitude: Double
    public let longitude: Double
    public let accuracy: Double?
    public let heading: Double?
    public let horizontalFieldOfView: Double?

    public init(
        latitude: Double, longitude: Double, accuracy: Double?, heading: Double?, horizontalFieldOfView: Double? = nil,
        pitch: Double? = nil, roll: Double? = nil, verticalFieldOfView: Double? = nil, altitude: Double? = nil
    ) {
        self.pitch = pitch
        self.roll = roll
        self.verticalFieldOfView = verticalFieldOfView
        self.altitude = altitude
        self.latitude = latitude
        self.longitude = longitude
        self.accuracy = accuracy
        self.heading = heading
        self.horizontalFieldOfView = horizontalFieldOfView
    }

    public static func read(_ url: URL) -> PhotoLocation? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
            let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [String: Any],
            let gps = properties[kCGImagePropertyGPSDictionary as String] as? [String: Any],
            let latitude = gps[kCGImagePropertyGPSLatitude as String] as? Double,
            let longitude = gps[kCGImagePropertyGPSLongitude as String] as? Double,
            let latRef = gps[kCGImagePropertyGPSLatitudeRef as String] as? String,
            let lonRef = gps[kCGImagePropertyGPSLongitudeRef as String] as? String,
            ["N", "S"].contains(latRef), ["E", "W"].contains(lonRef),
            latitude.isFinite, longitude.isFinite, (0...90).contains(latitude), (0...180).contains(longitude)
        else { return nil }
        let accuracy = gps[kCGImagePropertyGPSHPositioningError as String] as? Double
        let camera = PhotoCameraMetadata(source: source, properties: properties)
        return PhotoLocation(
            latitude: latRef == "S" ? -latitude : latitude,
            longitude: lonRef == "W" ? -longitude : longitude,
            accuracy: accuracy.flatMap { $0.isFinite && (0...20_000_000).contains($0) ? $0 : nil },
            heading: camera.heading, horizontalFieldOfView: camera.horizontalFieldOfView, pitch: camera.pitch,
            roll: camera.roll, verticalFieldOfView: camera.verticalFieldOfView,
            altitude: (gps[kCGImagePropertyGPSAltitude as String] as? Double).map {
                (gps[kCGImagePropertyGPSAltitudeRef as String] as? Int == 1) ? -$0 : $0
            })
    }

    public func adding(to data: Data) throws -> Data {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil),
            let type = CGImageSourceGetType(source)
        else { throw MobileError("Cannot attach photo location.") }
        let output = NSMutableData()
        guard let destination = CGImageDestinationCreateWithData(output, type, 1, nil) else {
            throw MobileError("Cannot attach photo location.")
        }
        let metadata = CGImageMetadataCreateMutable()
        var properties: [CFString: Any] = [
            kCGImagePropertyGPSLatitude: abs(latitude),
            kCGImagePropertyGPSLatitudeRef: latitude < 0 ? "S" : "N",
            kCGImagePropertyGPSLongitude: abs(longitude),
            kCGImagePropertyGPSLongitudeRef: longitude < 0 ? "W" : "E",
        ]
        // ImageIO writes this field in whole metres. Never round to a tighter accuracy.
        if let accuracy { properties[kCGImagePropertyGPSHPositioningError] = ceil(accuracy) }
        if let heading {
            properties[kCGImagePropertyGPSImgDirection] = heading
            properties[kCGImagePropertyGPSImgDirectionRef] = "T"
        }
        if let altitude, altitude.isFinite {
            // ImageIO stores GPS altitude in whole metres.
            properties[kCGImagePropertyGPSAltitude] = abs(altitude).rounded()
            properties[kCGImagePropertyGPSAltitudeRef] = altitude < 0 ? 1 : 0
        }
        if pitch != nil || roll != nil {
            guard
                CGImageMetadataRegisterNamespaceForPrefix(
                    metadata, "https://alphaoutdoors.com/echo/camera/1.0/" as CFString, "echo" as CFString, nil
                )
            else { throw MobileError("Cannot encode camera orientation.") }
            let orientation = ["CameraPitchDegrees": pitch, "CameraRollDegrees": roll]
            for (name, value) in orientation {
                if let value, value.isFinite {
                    guard
                        CGImageMetadataSetValueWithPath(
                            metadata, nil, "echo:\(name)" as CFString, NSNumber(value: value))
                    else { throw MobileError("Cannot encode camera orientation.") }
                }
            }
        }
        for (key, value) in properties {
            guard
                CGImageMetadataSetValueMatchingImageProperty(
                    metadata, kCGImagePropertyGPSDictionary, key, value as CFTypeRef)
            else {
                throw MobileError("Cannot encode photo location.")
            }
        }
        let options = [kCGImageDestinationMetadata: metadata, kCGImageDestinationMergeMetadata: true] as CFDictionary
        var error: Unmanaged<CFError>?
        guard CGImageDestinationCopyImageSource(destination, source, options, &error) else {
            let detail = error?.takeRetainedValue()
            throw MobileError(detail.map { String(describing: $0) } ?? "Cannot attach photo location.")
        }
        return output as Data
    }
}
