import Foundation

public struct FieldNoteStore {
    private let url: URL
    private let files: FileManager

    public init(directory: URL, files: FileManager) {
        self.url = directory.appendingPathComponent("field-notes.json")
        self.files = files
    }

    public func read() throws -> [FieldNote] {
        guard files.fileExists(atPath: url.path) else { return [] }
        let values = try url.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey])
        guard values.isRegularFile == true, values.isSymbolicLink != true else {
            throw MobileError("Invalid field notes file.")
        }
        return try JSONDecoder().decode([FieldNote].self, from: Data(contentsOf: url))
    }

    public func save(_ notes: [FieldNote]) throws {
        try JSONEncoder().encode(notes).write(to: url, options: [.atomic, .completeFileProtectionUnlessOpen])
    }
}
