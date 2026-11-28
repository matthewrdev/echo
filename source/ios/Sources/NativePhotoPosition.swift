import Foundation

struct NativePhotoPosition: Encodable, Sendable {
    let latitude: Double
    let longitude: Double
    let altitude: Double?
    let uncertaintyMetres: Double
}
