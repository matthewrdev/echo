import Foundation

public struct SharedSettingsConflict: LocalizedError {
    public let key: String
    public var errorDescription: String? {
        "Choose which version of \(key) to keep on both devices."
    }
}
