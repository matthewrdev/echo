import Foundation

public struct PhoneDepthExecution: Codable, Sendable {
    public let component: String
    public let requestedBackend: String
    public let actualBackend: String
    public let device: String?
    public let fallbackReason: String?
    public let levelWidth: Int?
    public let acceleratedSearches: Int
    public let cpuSearches: Int
    public let validatedSearches: Int
    public let correctedSearches: Int
}
