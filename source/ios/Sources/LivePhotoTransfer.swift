import EchoMobile
import SwiftUI

@MainActor
final class LivePhotoTransfer: ObservableObject {
    @Published private(set) var status = ""
    @Published private(set) var active = false
    private var tail: Task<Void, Never>?
    private var sent = 0
    private var session = UUID()

    func begin(_ pairing: DesktopPairing) {
        session = UUID()
        active = true
        sent = 0
        status = "Sending new shots to " + pairing.projectName
    }

    func stop() {
        session = UUID()
        active = false
        status = ""
        tail?.cancel()
        tail = nil
    }

    func add(_ file: URL, project: CaptureProject, pairing: DesktopPairing, client: any DesktopTransferClient) {
        guard active else { return }
        let captureSet = "\(project.name.prefix(55)) · \(project.id.uuidString.prefix(8))"
        tail = Task { [weak self, previous = tail, session] in
            await previous?.value
            guard let self, self.session == session, self.active else { return }
            do {
                _ = try await client.upload(file: file, captureSet: captureSet, pairing: pairing)
                guard self.session == session else { return }
                self.sent += 1
                self.status = "\(self.sent) confirmed by \(pairing.projectName)"
            } catch {
                guard self.session == session else { return }
                self.active = false
                self.status = "Transfer paused. Use Send to Mac to retry. " + error.localizedDescription
            }
        }
    }
}
