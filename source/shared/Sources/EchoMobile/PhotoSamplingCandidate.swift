import Foundation

public struct PhotoSamplingCandidate: Sendable {
    public let url: URL
    public let location: PhotoLocation?

    public init(url: URL, location: PhotoLocation?) {
        self.url = url
        self.location = location
    }
}
