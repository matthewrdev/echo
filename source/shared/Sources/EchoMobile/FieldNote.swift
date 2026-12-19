import Foundation

public struct FieldNote: Identifiable, Codable, Sendable {
    public let id: UUID
    public let date: Date
    public let text: String
    public let photoName: String?
    public let latitude: Double?
    public let longitude: Double?
    public let audio: Data?

    public init(text: String, photo: URL?, location: PhotoLocation?, audio: Data?) throws {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty || audio?.isEmpty == false else { throw MobileError("Add text or a voice recording.") }
        id = UUID()
        date = Date()
        self.text = trimmed
        photoName = photo?.lastPathComponent
        latitude = location?.latitude
        longitude = location?.longitude
        self.audio = audio
    }
}
