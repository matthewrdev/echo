import Foundation

@MainActor
public protocol QuickTransferDownloading: AnyObject {
    func original(_ photo: QuickTransferPhoto) async throws -> Data
    func thumbnail(_ photo: QuickTransferPhoto) async throws -> Data?
    func location(_ photo: QuickTransferPhoto) async throws -> QuickTransferPhotoLocation?
}
