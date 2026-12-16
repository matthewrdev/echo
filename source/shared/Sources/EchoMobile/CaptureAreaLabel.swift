import EchoMaps
import Foundation

public struct CaptureAreaLabel: Identifiable, Equatable {
    public let id: String
    public let name: String
    public let coordinate: MapCoordinate
    public let details: [String]

    public init?(id: String, name: String, ring: [MapCoordinate], details: [String]) {
        guard ring.count >= 3, let origin = ring.first,
            let south = ring.map(\.latitude).min(), let north = ring.map(\.latitude).max(), north > south
        else { return nil }
        // Put the label inside the widest part of the middle scanline, even in a concave area.
        let latitude = (north + south) / 2
        let x = ring.map { ($0.longitude - origin.longitude + 540).truncatingRemainder(dividingBy: 360) - 180 }
        var crossings: [Double] = []
        for i in ring.indices {
            let j = (i + 1) % ring.count
            let a = ring[i].latitude
            let b = ring[j].latitude
            if (a > latitude) != (b > latitude) {
                crossings.append(x[i] + (latitude - a) / (b - a) * (x[j] - x[i]))
            }
        }
        crossings.sort()
        var width = 0.0
        var center = 0.0
        for i in stride(from: 1, to: crossings.count, by: 2) {
            let span = crossings[i] - crossings[i - 1]
            if span > width {
                width = span
                center = crossings[i - 1] + span / 2
            }
        }
        guard width > 0 else { return nil }
        self.id = id
        self.name = name
        self.details = details
        coordinate = MapCoordinate(
            latitude: latitude,
            longitude: (origin.longitude + center + 540).truncatingRemainder(dividingBy: 360) - 180)
    }
}
