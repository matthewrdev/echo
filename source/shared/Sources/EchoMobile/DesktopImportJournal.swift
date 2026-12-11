import Foundation

public struct DesktopImportJournal: Codable, Sendable {
    public let projectID: String
    public let remaining: [String: String]

    public init(projectID: String, photos: [DesktopOriginalPhoto]) {
        self.projectID = projectID
        remaining = Dictionary(photos.map { ($0.id, $0.sha256) }, uniquingKeysWith: { first, _ in first })
    }

    public func selection(in catalog: DesktopPhotoCatalog) -> Set<String> {
        guard catalog.projectId == projectID else { return [] }
        return Set(catalog.photos.filter { $0.available && remaining[$0.id] == $0.sha256 }.map(\.id))
    }

    public func save(to url: URL) throws {
        try JSONEncoder().encode(self).write(to: url, options: .atomic)
    }
}
