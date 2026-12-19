import ARKit
import SwiftUI

struct ScanLibraryView: View {
    let library: ScanLibrary
    @Environment(\.dismiss) private var dismiss
    @State private var scans: [URL] = []
    @State private var loaded = false
    @State private var capture = false
    @State private var error: String?
    @State private var deletion: URL?

    var body: some View {
        NavigationStack {
            List {
                Section {
                    if ARWorldTrackingConfiguration.supportsSceneReconstruction(.mesh) {
                        Button("New LiDAR scan", systemImage: "viewfinder") { capture = true }
                            .disabled(!loaded)
                    } else {
                        Text("New scans require an iPhone or iPad with LiDAR.")
                    }
                    Text(
                        "Scans use local coordinates in metres and stay separate from photo projects. Optional photos include camera positions and calibration."
                    ).font(.footnote)
                    if let error { Text(error).foregroundStyle(.red) }
                }
                Section("Saved scans") {
                    ForEach(scans, id: \.self) { url in
                        NavigationLink {
                            ScanDetailView(library: library, url: url)
                        } label: {
                            Label(url.deletingPathExtension().lastPathComponent, systemImage: "cube")
                        }.swipeActions {
                            Button("Delete", role: .destructive) { deletion = url }
                        }
                    }
                }
            }
            .navigationTitle("LiDAR scans")
            .toolbar { Button("Done") { dismiss() } }
            .task(id: capture) {
                if !capture {
                    do {
                        scans = try await library.list()
                        loaded = true
                    } catch { self.error = error.localizedDescription }
                }
            }
            .fullScreenCover(isPresented: $capture) { ScanCaptureView(library: library) }
            .confirmationDialog(
                "Delete scan and its photos?",
                isPresented: Binding(
                    get: { deletion != nil }, set: { if !$0 { deletion = nil } }
                ), titleVisibility: .visible, presenting: deletion
            ) { url in
                Button("Delete scan", role: .destructive) {
                    Task {
                        do {
                            try await library.remove(url)
                            scans.removeAll { $0 == url }
                        } catch { self.error = error.localizedDescription }
                    }
                }
            }
        }
    }
}
