import AppKit

struct SourceObjectMask: Decodable {
    let width: Int
    let height: Int
    let labels: Data

    func overlay() -> CGImage? {
        guard (1...4096).contains(width), (1...4096).contains(height), labels.count == width * height else {
            return nil
        }
        var pixels = Data(capacity: labels.count * 4)
        for value in labels {
            switch value {
            case 1: pixels.append(contentsOf: [255, 70, 70, 160])
            case 2: pixels.append(contentsOf: [0, 220, 255, 160])
            default: pixels.append(contentsOf: [0, 0, 0, 0])
            }
        }
        guard let provider = CGDataProvider(data: pixels as CFData) else { return nil }
        return CGImage(
            width: width, height: height, bitsPerComponent: 8, bitsPerPixel: 32, bytesPerRow: width * 4,
            space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.last.rawValue),
            provider: provider, decode: nil, shouldInterpolate: false, intent: .defaultIntent)
    }
}
