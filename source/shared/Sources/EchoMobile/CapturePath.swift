import CoreLocation
import EchoMaps
import Foundation

public struct CapturePath: Codable, Equatable {
    public private(set) var segments: [[FlightCoordinate]] = []

    public init() {}

    public mutating func record(_ pose: PhotoLocation, continuing: Bool) -> Bool {
        guard let accuracy = pose.accuracy, (0...25).contains(accuracy) else { return false }
        let point = FlightCoordinate(latitude: pose.latitude, longitude: pose.longitude)
        guard point.valid, abs(point.latitude) <= 85 else { return false }
        if continuing, let last = segments.last?.last {
            let here = CLLocation(latitude: point.latitude, longitude: point.longitude)
            let distance = here.distance(from: CLLocation(latitude: last.latitude, longitude: last.longitude))
            guard distance >= max(2, accuracy * 0.5) else { return false }
            if distance < 60 {
                segments[segments.count - 1].append(point)
                return true
            }
        }
        segments.append([point])
        return true
    }

    public var shapes: [MapShape] {
        var result: [MapShape] = []
        for segment in segments where segment.count > 1 {
            let points = segment.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
            result.append(MapShape(coordinates: points, color: "#b436ee", closed: false, lineWidth: 4))
            let strideLength = max(1, points.count / 10)
            for index in stride(from: points.count - 1, through: 1, by: strideLength) {
                let tip = points[index]
                let previous = points[index - 1]
                let longitudeScale = cos(tip.latitude * .pi / 180)
                let x = (previous.longitude - tip.longitude) * longitudeScale
                let y = previous.latitude - tip.latitude
                let length = hypot(x, y)
                guard length > 0 else { continue }
                let scale = min(length * 0.65, 3 / 111320.0) / length
                let wings = [-0.6, 0.6].map { side in
                    MapCoordinate(
                        latitude: tip.latitude + (y + x * side) * scale,
                        longitude: tip.longitude + (x - y * side) * scale / longitudeScale)
                }
                result.append(
                    MapShape(coordinates: [wings[0], tip, wings[1]], color: "#8717bf", closed: false, lineWidth: 3))
            }
        }
        return result
    }
}
