import Foundation

protocol StandaloneModelReading {
    func open(_ url: URL) async throws -> StandaloneModelDocument
}
