import Foundation

public struct DesktopPhotoCatalog: Codable, Sendable {
    public let projectId: String
    public let photos: [DesktopOriginalPhoto]
}
