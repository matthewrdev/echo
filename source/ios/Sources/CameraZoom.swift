import Foundation

struct CameraZoom {
    let factor: CGFloat
    let magnification: CGFloat

    var title: String {
        Double(magnification).formatted(.number.precision(.fractionLength(0...1))) + "×"
    }

    static func presets(hasUltraWide: Bool, switches: [CGFloat], range: ClosedRange<CGFloat>) -> [CameraZoom] {
        // Virtual cameras measure zoom from their widest lens. The wide camera is the user's 1×.
        let wide = hasUltraWide ? switches.first ?? 1 : 1
        let factors = Set([CGFloat(1), wide, wide * 2] + switches)
        return factors.filter(range.contains).sorted().map {
            CameraZoom(factor: $0, magnification: $0 / wide)
        }
    }

    func fieldOfView(atMinimumZoom degrees: Double) -> Double {
        2 * atan(tan(degrees * .pi / 360) / Double(factor)) * 180 / .pi
    }
}
