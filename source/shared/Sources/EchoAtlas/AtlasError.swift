import Foundation

struct AtlasError: LocalizedError {
    let errorDescription: String?

    init(_ message: String) { errorDescription = message }
}
