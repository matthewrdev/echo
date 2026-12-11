import Foundation

struct NativePhotoSubsetResult: Decodable {
    let keptPaths: [String]
    let algorithmVersion: String
    let explanation: String
}
