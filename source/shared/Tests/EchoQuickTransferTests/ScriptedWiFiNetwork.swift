import EchoQuickTransfer

@MainActor
final class ScriptedWiFiNetwork: QuickTransferWiFiNetwork {
    var networks: [String?] = []
    var applyError: Error?
    var holdApply = false
    var didApply = false
    var reads = 0
    var removed: [String] = []
    private var continuation: CheckedContinuation<Void, Never>?

    func apply(_ credentials: QuickTransferCredentials) async throws {
        didApply = true
        if holdApply { await withCheckedContinuation { continuation = $0 } }
        if let applyError { throw applyError }
    }

    func finishApply() {
        continuation?.resume()
        continuation = nil
    }

    func currentSSID() async -> String? {
        reads += 1
        guard !networks.isEmpty else { return nil }
        return networks.removeFirst()
    }

    func remove(ssid: String) { removed.append(ssid) }
}
