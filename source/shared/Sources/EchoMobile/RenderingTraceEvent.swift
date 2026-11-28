import Foundation

struct RenderingTraceEvent: Encodable {
    let name: String
    let cat = "rendering"
    let ph = "X"
    let ts: Double
    let dur: Double
    let pid = 1
    let tid: Int
}
