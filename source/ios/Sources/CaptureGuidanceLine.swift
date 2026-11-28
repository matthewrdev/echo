import Foundation

struct CaptureGuidanceLine: Decodable {
    let start: CaptureGuidancePoint
    let end: CaptureGuidancePoint
}
