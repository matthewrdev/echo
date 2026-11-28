import EchoMobile
import Foundation

struct NativeAlignmentRequest: Encodable, Sendable {
    let version = 1
    let polygon: ProcessingPolygon?
    let settings: PhoneProcessingSettings
    var cacheDirectory: String? = nil
    var finalRefinement = false
    let target: String
    let captureId: String
    let name: String
    let inputDirectory: String
    let outputPath: String
    let photos: [NativePhotoInput]
}
