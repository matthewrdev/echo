import Foundation
import ImageIO

public struct PhotoCameraMetadata {
    public let heading: Double?
    public let pitch: Double?
    public let roll: Double?
    public let verticalFieldOfView: Double?
    public let horizontalFieldOfView: Double?

    public init(source: CGImageSource, properties: [String: Any]) {
        let gps = properties[kCGImagePropertyGPSDictionary as String] as? [String: Any]
        let direction = gps?[kCGImagePropertyGPSImgDirection as String] as? Double
        var yaw: Double?
        var tilt: Double?
        var bank: Double?
        if let metadata = CGImageSourceCopyMetadataAtIndex(source, 0, nil) {
            CGImageMetadataEnumerateTagsUsingBlock(metadata, nil, nil) { _, tag in
                if let name = CGImageMetadataTagCopyName(tag) as String?,
                    let raw = CGImageMetadataTagCopyValue(tag), let number = Double(String(describing: raw)),
                    number.isFinite
                {
                    if name == "GimbalYawDegree" { yaw = number }
                    if ["GimbalPitchDegree", "CameraPitchDegrees"].contains(name), abs(number) <= 90 { tilt = number }
                    if ["GimbalRollDegree", "CameraRollDegrees"].contains(name), abs(number) <= 180 { bank = number }
                }
                return true
            }
        }
        pitch = tilt
        roll = bank
        if gps?[kCGImagePropertyGPSImgDirectionRef as String] as? String == "T",
            let direction, direction.isFinite, (0..<360).contains(direction)
        {
            heading = direction
        } else {
            heading = yaw.map { ($0.truncatingRemainder(dividingBy: 360) + 360).truncatingRemainder(dividingBy: 360) }
        }
        let exif = properties[kCGImagePropertyExifDictionary as String] as? [String: Any]
        let focal = exif?[kCGImagePropertyExifFocalLenIn35mmFilm as String] as? Double ?? 0
        let width = properties[kCGImagePropertyPixelWidth as String] as? Double ?? 0
        let height = properties[kCGImagePropertyPixelHeight as String] as? Double ?? 0
        let orientation = properties[kCGImagePropertyOrientation as String] as? Int ?? 1
        let displayWidth = (5...8).contains(orientation) ? height : width
        if focal.isFinite, focal > 0, width > 0, height > 0 {
            let displayHeight = (5...8).contains(orientation) ? width : height
            verticalFieldOfView = 2 * atan(18 * displayHeight / max(width, height) / focal) * 180 / .pi
            horizontalFieldOfView = 2 * atan(18 * displayWidth / max(width, height) / focal) * 180 / .pi
        } else {
            horizontalFieldOfView = nil
            verticalFieldOfView = nil
        }
    }
}
