import ARKit
import AVFoundation
import EchoMobile
import SwiftUI

struct ScanCaptureView: View {
    let library: ScanLibrary
    @StateObject private var session = ScanSession()
    @State private var saving = false
    @State private var discard = false
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        ScanSurface(session: session)
            .ignoresSafeArea()
            .safeAreaInset(edge: .top) {
                HStack {
                    Button("Cancel") { discard = true }
                    Spacer()
                    Text("\(session.triangleCount) triangles · \(session.photos.count) photos").font(.caption)
                }.padding().background(.regularMaterial)
            }
            .safeAreaInset(edge: .bottom) {
                VStack(spacing: 14) {
                    if let error = session.error {
                        Text(error).foregroundStyle(.red)
                    } else if saving {
                        ProgressView("Saving scan…")
                    } else if session.triangleCount > 500000 {
                        Text("Scan too large. Start a smaller scan.")
                    } else if session.ready {
                        Text(
                            "Move slowly. Mint lines show scanned surfaces. Photos retain camera poses for offline use."
                        )
                    } else {
                        Text("Aim at a surface and move slowly to establish tracking.")
                    }
                    HStack {
                        Button("Add photo", systemImage: "camera") { session.takePhoto() }.disabled(
                            !session.ready || session.photos.count >= 30)
                        Button("Save scan", systemImage: "checkmark") {
                            saving = true
                            Task {
                                do {
                                    let scan = try session.finish()
                                    try await library.save(scan)
                                    dismiss()
                                } catch {
                                    saving = false
                                    session.error = error.localizedDescription
                                    session.start()
                                }
                            }
                        }.buttonStyle(.borderedProminent)
                            .disabled(!session.ready || !(1...500000).contains(session.triangleCount))
                    }
                }.font(.subheadline).multilineTextAlignment(.center).padding().frame(maxWidth: .infinity).background(
                    .regularMaterial)
            }
            .disabled(saving)
            .confirmationDialog("Discard this scan?", isPresented: $discard, titleVisibility: .visible) {
                Button("Discard scan", role: .destructive) { dismiss() }
            }
            .task {
                guard await AVCaptureDevice.requestAccess(for: .video) else {
                    session.error = "Allow camera access for Echo in Settings."
                    return
                }
                guard !Task.isCancelled else { return }
                session.start()
                while !Task.isCancelled {
                    session.refresh()
                    do { try await Task.sleep(for: .milliseconds(400)) } catch { return }
                }
            }
            .onDisappear { session.view.session.pause() }
    }
}
