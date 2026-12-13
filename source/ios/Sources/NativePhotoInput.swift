import Foundation

struct NativePhotoInput: Encodable, Sendable {
    let attitude: NativePhotoAttitude?
    let gps: NativePhotoPosition?
    let id: String
    let name: String
    let width: Int
    let height: Int
    let focalPixels: Double
}
