import EchoMobile
import SwiftUI

struct TransferView: View {
    let client: DesktopTransferClient
    let activity: ForegroundActivity
    let project: CaptureProject
    let photos: [URL]
    let pairing: DesktopPairing
    let startCamera: () -> Void
    @State private var working = false
    @State private var sent = 0
    @State private var skipped = 0
    @State private var message: String?
    @State private var operation: Task<Void, Never>?

    var body: some View {
        Form {
            Section {
                Label(pairing.projectName, systemImage: "laptopcomputer").font(.headline)
                Text("\(photos.count) photos will be added to this desktop project as a new capture set.")
                Button("Send photos") { send(pairing) }.disabled(working)
            }
            Section("Live transfer") {
                Button("Open camera and send new shots", systemImage: "camera") { startCamera() }.disabled(working)
                Text(
                    "New originals will upload to this Mac while you capture. Close the camera to end this session. Keep Echo open until transfers finish."
                )
            }
            if working {
                Section {
                    ProgressView(value: Double(sent), total: Double(max(photos.count, 1)))
                    Text("Confirmed \(sent) of \(photos.count) photos")
                    if skipped > 0 { Text("\(skipped) already on your Mac") }
                    Button("Stop", role: .cancel) { operation?.cancel() }
                }
            }
            if let message { Section { Text(message).textSelection(.enabled) } }
            Section {
                Text(
                    "Originals stay on this device. If Wi-Fi drops, send again and Echo will skip imported photos. To start reconstruction, choose Workflow → Process → Process on Mac."
                ).foregroundStyle(.secondary)
            }
        }
        .onDisappear { operation?.cancel() }
    }

    private func send(_ pairing: DesktopPairing) {
        working = true
        sent = 0
        skipped = 0
        message = nil
        operation = activity.keepAwake {
            defer { working = false }
            do {
                try await client.upload(
                    files: photos, captureSet: "\(project.name.prefix(55)) · \(project.id.uuidString.prefix(8))",
                    pairing: pairing
                ) { progress in
                    sent = progress.confirmed
                    skipped = progress.skipped
                }
                message = "All \(sent) photos are saved in \(pairing.projectName) on your Mac."
                if skipped > 0 {
                    message?.append(" Echo skipped \(skipped) already in this capture set.")
                }
            } catch _ where Task.isCancelled {
                message = "Stopped after \(sent) confirmations. Send again to resume."
            } catch {
                message = "\(sent) photos confirmed. You can safely send again. \(error.localizedDescription)"
            }
        }
    }
}
