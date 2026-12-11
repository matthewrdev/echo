import EchoQuickTransfer
import Foundation

@MainActor
final class ScriptedWirelessDrone: QuickTransferBluetooth, QuickTransferWiFiConnecting,
    QuickTransferPhotoSession, QuickTransferDownloading
{
    var pages: [[QuickTransferPhoto]] = []
    var calls: [String] = []
    var failDownload: UInt32?
    var holdDownload = false
    var didRequestDownload = false
    private var continuation: CheckedContinuation<Data, Never>?
    var hasMore: Bool { !pages.isEmpty }

    func scan() async throws -> [QuickTransferDevice] {
        calls.append("scan")
        return [QuickTransferDevice(id: UUID(), name: "DJI test")]
    }

    func connect(_ device: QuickTransferDevice, status: (String) -> Void) async throws -> QuickTransferCredentials {
        calls.append("pair")
        return QuickTransferCredentials(ssid: "drone", password: "private-password")
    }

    func join(_ credentials: QuickTransferCredentials) async throws { calls.append("wifi") }
    func leave() { calls.append("leave") }
    func open() async throws { calls.append("open") }
    func close() { calls.append("close") }
    func checkConnection() throws {}

    func nextPage() async throws -> [QuickTransferPhoto] {
        calls.append("page")
        return pages.isEmpty ? [] : pages.removeFirst()
    }

    func original(_ photo: QuickTransferPhoto) async throws -> Data {
        didRequestDownload = true
        if failDownload == photo.id { throw NSError(domain: "TestDownload", code: 1) }
        if holdDownload { return await withCheckedContinuation { continuation = $0 } }
        return Data([0xff, 0xd8, 0xff, 0xd9])
    }

    func finishDownload() {
        continuation?.resume(returning: Data([0xff, 0xd8, 0xff, 0xd9]))
        continuation = nil
    }

    func thumbnail(_ photo: QuickTransferPhoto) async throws -> Data? { nil }
    func location(_ photo: QuickTransferPhoto) async throws -> QuickTransferPhotoLocation? { nil }
}
