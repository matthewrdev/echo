import Foundation

public struct CaptureTerrain: Codable, Sendable {
    public let projectId: String
    public let sourceId: String
    public let name: String
    public let verticalDatum: String
    public let attribution: String
    let columns: Int
    let rows: Int
    let west: Double
    let north: Double
    let longitudeStep: Double
    let latitudeStep: Double
    let samples: Data

    public var corners: [ProcessingCoordinate] {
        let east = west + Double(columns) * longitudeStep
        let south = north - Double(rows) * latitudeStep
        return [
            .init(latitude: north, longitude: west), .init(latitude: north, longitude: east),
            .init(latitude: south, longitude: east), .init(latitude: south, longitude: west),
        ]
    }

    public func validate() throws {
        guard columns == 512, rows == 512, samples.count == columns * rows * 4,
            longitudeStep > 0, latitudeStep > 0, abs(west) <= 180, abs(north) <= 85
        else { throw MobileError("Invalid elevation grid. Download the DEM again.") }
    }

    public func elevation(latitude: Double, longitude: Double) -> Double? {
        let column = (longitude - west) / longitudeStep
        let row = (north - latitude) / latitudeStep
        guard column >= 0, column < Double(columns), row >= 0, row < Double(rows),
            columns == 512, rows == 512, samples.count == columns * rows * 4
        else { return nil }
        let offset = (Int(row) * columns + Int(column)) * 4
        let bits = samples.withUnsafeBytes { $0.loadUnaligned(fromByteOffset: offset, as: UInt32.self) }
        let value = Float(bitPattern: UInt32(littleEndian: bits))
        return value.isFinite ? Double(value) : nil
    }
}
