import Foundation

enum ProcessingDuration {
    static func format(_ milliseconds: Double) -> String {
        if milliseconds >= 60_000 {
            return String(
                format: "%dm %.1fs", Int(milliseconds / 60_000),
                milliseconds.truncatingRemainder(dividingBy: 60_000) / 1000)
        }
        if milliseconds >= 1000 { return String(format: "%.2f s", milliseconds / 1000) }
        return String(format: "%.2f ms", milliseconds)
    }
}
