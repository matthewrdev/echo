import EchoMaps
import Foundation
import simd

public struct PlannedTrack: Codable, Sendable, Equatable {
    public let name: String
    public let segments: [[FlightCoordinate]]

    public init(name: String, segments: [[FlightCoordinate]]) throws {
        guard !name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty,
            name.rangeOfCharacter(from: .controlCharacters) == nil
        else { throw MobileError("Choose a track with a valid filename.") }
        guard !segments.isEmpty, segments.allSatisfy({ $0.count >= 2 }),
            segments.reduce(0, { $0 + $1.count }) <= 10000
        else { throw MobileError("Choose a track or route with 2–10,000 points.") }
        guard segments.allSatisfy({ $0.allSatisfy { $0.valid && abs($0.latitude) <= 85 } }) else {
            throw MobileError("Choose a valid track within 85° of the equator.")
        }
        self.name = name
        self.segments = segments
        guard length > 0 else { throw MobileError("The track needs at least two distinct positions.") }
    }

    public init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        try self.init(
            name: values.decode(String.self, forKey: .name),
            segments: values.decode([[FlightCoordinate]].self, forKey: .segments))
    }

    public var shapes: [MapShape] {
        segments.map { path in
            MapShape(
                coordinates: path.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) },
                color: "#1686ff", closed: false)
        }
    }

    public var length: Double {
        segments.reduce(0) { total, path in
            total + zip(path, path.dropFirst()).reduce(0.0) { $0 + simd_length(offset($1.1, from: $1.0)) }
        }
    }

    /// Approximate horizontal distance in metres to the closest leg, excluding gaps between segments.
    public func distance(from location: FlightCoordinate) -> Double {
        var closest = Double.infinity
        for path in segments {
            var start = offset(path[0], from: location)
            for point in path.dropFirst() {
                let delta = offset(point, from: location) - start
                let squared = simd_length_squared(delta)
                let t = squared > 0 ? min(1, max(0, -simd_dot(start, delta) / squared)) : 0
                closest = min(closest, simd_length_squared(start + t * delta))
                start += delta
            }
        }
        return sqrt(closest)
    }

    private func offset(_ point: FlightCoordinate, from origin: FlightCoordinate) -> SIMD2<Double> {
        var longitude = point.longitude - origin.longitude
        if longitude > 180 { longitude -= 360 }
        if longitude < -180 { longitude += 360 }
        return SIMD2(longitude * cos(origin.latitude * .pi / 180), point.latitude - origin.latitude) * 111195.08
    }
}
