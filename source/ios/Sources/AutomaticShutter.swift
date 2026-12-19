import Foundation

struct AutomaticShutter {
    private var previousShift: Double?
    private var previousTime = 0.0

    mutating func shouldCapture(_ result: CaptureGuidanceResult?, template: CaptureTemplate, now: Double) -> Bool {
        guard let result, result.state == "overlap", result.previewSuitable == true, let time = result.previewTime,
            result.correspondences.count >= 8, now - time < 0.8
        else {
            previousShift = nil
            return false
        }
        let offsets = result.correspondences.map {
            hypot($0.current.x - $0.reference.x, $0.current.y - $0.reference.y)
        }.sorted()
        let shift = offsets[offsets.count / 2]
        guard shift >= template.minimumShift, shift <= 0.40 else {
            previousShift = nil
            return false
        }
        defer { previousTime = now }
        if let previousShift, now - previousTime < 1, abs(previousShift - shift) < 0.018 {
            self.previousShift = nil
            return true
        }
        previousShift = shift
        return false
    }

    // Evaluate clipped pixels and local contrast on a sparse preview grid.
    static func suitable(_ pixels: [UInt8], width: Int, height: Int) -> Bool {
        guard width > 2, height > 2, pixels.count == width * height else { return false }
        var count = 0
        var clipped = 0
        var detail = 0
        for y in stride(from: 1, to: height - 1, by: 4) {
            for x in stride(from: 1, to: width - 1, by: 4) {
                let i = y * width + x
                let value = Int(pixels[i])
                if value < 8 || value > 247 { clipped += 1 }
                let horizontal = Int(pixels[i - 1]) + Int(pixels[i + 1])
                let vertical = Int(pixels[i - width]) + Int(pixels[i + width])
                detail += abs(4 * value - horizontal - vertical)
                count += 1
            }
        }
        return clipped * 4 < count && detail > count * 6
    }
}
