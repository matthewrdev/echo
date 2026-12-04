import Foundation

protocol StandaloneModelReading {
    func load(_ url: URL) async throws -> ArtifactPresentation
}
