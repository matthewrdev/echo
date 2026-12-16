import Foundation

public struct CapturePhotoGroup: Identifiable {
    public var id: String? { name }
    public let name: String?
    public let photos: [URL]
}
