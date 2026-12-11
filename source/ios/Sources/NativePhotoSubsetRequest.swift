import EchoMobile
import Foundation

struct NativePhotoSubsetRequest: Encodable {
    let paths: [String]
    let options: PhotoLikenessOptions
}
