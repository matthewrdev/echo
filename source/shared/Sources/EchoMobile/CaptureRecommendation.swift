import Foundation

public struct CaptureRecommendation: Identifiable, Sendable, Encodable {
    public let id: String
    public let title: String
    public let action: String
    public let photoIDs: [String]

    public init(id: String, title: String, action: String, photoIDs: [String] = []) {
        self.id = id
        self.title = title
        self.action = action
        self.photoIDs = photoIDs
    }
}
