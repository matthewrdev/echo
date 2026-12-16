import AppKit
import EchoMaps
import EchoMobile

struct RegionRelief {
    let image: MapImageOverlay
    let caption: String
    let raster: NSImage

    init(grid: CaptureTerrain) throws {
        try grid.validate()
        let corners = grid.corners.map { MapCoordinate(latitude: $0.latitude, longitude: $0.longitude) }
        let size = 512
        let dx = (corners[1].longitude - corners[0].longitude) / Double(size)
        let dy = (corners[0].latitude - corners[2].latitude) / Double(size)
        let width = dx * 111320 * cos(corners[0].latitude * .pi / 180)
        let height = dy * 111320
        var samples = [Double]()
        samples.reserveCapacity(size * size)
        for row in 0..<size {
            try Task.checkCancellation()
            for column in 0..<size {
                samples.append(
                    grid.elevation(
                        latitude: corners[0].latitude - (Double(row) + 0.5) * dy,
                        longitude: corners[0].longitude + (Double(column) + 0.5) * dx) ?? .nan)
            }
        }
        let valid = samples.filter(\.isFinite)
        guard let low = valid.min(), let high = valid.max(),
            let bitmap = NSBitmapImageRep(
                bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size,
                bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                bytesPerRow: size * 4, bitsPerPixel: 32), let pixels = bitmap.bitmapData
        else { throw CLIError(message: "No elevation data in this area.") }
        for i in samples.indices {
            let z = samples[i]
            let p = pixels.advanced(by: i * 4)
            guard z.isFinite else {
                p.initialize(repeating: 0, count: 4)
                continue
            }
            let east = i % size == 0 || !samples[i - 1].isFinite ? 0 : (z - samples[i - 1]) / width
            let south = i < size || !samples[i - size].isFinite ? 0 : (z - samples[i - size]) / height
            let light = (0.707 + 0.5 * (east + south)) / sqrt(1 + east * east + south * south)
            let shade = 0.42 + 0.58 * max(0, light)
            let t = (z - low) / max(1, high - low)
            p[0] = UInt8((36 + 214 * t) * shade)
            p[1] = UInt8((110 + 90 * t) * shade)
            p[2] = UInt8((150 - 55 * t) * shade)
            p[3] = 255
        }
        guard let png = bitmap.representation(using: .png, properties: [:]) else { throw CocoaError(.fileWriteUnknown) }
        raster = NSImage(size: bitmap.size)
        raster.addRepresentation(bitmap)
        image = MapImageOverlay(
            dataURL: "data:image/png;base64," + png.base64EncodedString(), corners: corners, opacity: 0.7)
        caption =
            "Blue to gold · \(low.rounded().formatted())–\(high.rounded().formatted()) m · \(grid.verticalDatum)  \(grid.attribution)"
    }
}
