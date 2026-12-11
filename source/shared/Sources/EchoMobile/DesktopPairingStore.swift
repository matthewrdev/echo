import Foundation

public protocol DesktopPairingStore {
    func load() throws -> DesktopPairing?
    func save(_ pairing: DesktopPairing) throws
    func remove() throws
}
