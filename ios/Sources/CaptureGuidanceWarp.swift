import Foundation

struct CaptureGuidanceWarp: Decodable {
    let matrix: [Double]
    let inlierCount: Int
    let medianErrorPixels: Double
}
