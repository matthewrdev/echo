import Foundation

@MainActor
public protocol QuickTransferPhotoSession: AnyObject {
    var hasMore: Bool { get }
    func open() async throws
    func nextPage() async throws -> [QuickTransferPhoto]
    func checkConnection() throws
    func close()
}
