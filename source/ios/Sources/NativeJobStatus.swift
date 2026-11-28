import Foundation

struct NativeJobStatus: Decodable {
    let stage: String?
    let unit: String?
    let state: String
    let message: String
    let completed: Int
    let total: Int
}
