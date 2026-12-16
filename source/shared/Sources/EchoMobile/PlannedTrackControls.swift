import SwiftUI
import UniformTypeIdentifiers

public struct PlannedTrackControls: View {
    private let directory: URL
    @Binding private var track: PlannedTrack?
    @State private var importing = false
    @State private var removing = false
    @State private var busy = false
    @State private var error: String?

    public init(directory: URL, track: Binding<PlannedTrack?>) {
        self.directory = directory
        _track = track
    }

    public var body: some View {
        HStack {
            if let track {
                Image(systemName: "point.topleft.down.to.point.bottomright.curvepath").foregroundStyle(.blue)
                Text(track.name).lineLimit(1).truncationMode(.middle)
                Text(
                    Measurement(value: track.length, unit: UnitLength.meters).formatted(
                        .measurement(width: .abbreviated, usage: .road))
                )
                .fixedSize()
                Spacer()
                Menu("Track") {
                    Button("Replace planned track…") { importing = true }
                    Button("Remove planned track", role: .destructive) { removing = true }
                }.fixedSize()
            } else {
                Button("Import planned track…", systemImage: "point.topleft.down.to.point.bottomright.curvepath") {
                    importing = true
                }.accessibilityIdentifier("import-planned-track")
            }
            if busy { ProgressView().controlSize(.small) }
        }
        .disabled(busy)
        .fileImporter(isPresented: $importing, allowedContentTypes: [.data]) { result in
            do {
                let url = try result.get()
                let store = PlannedTrackStore(directory: directory)
                busy = true
                Task {
                    defer { busy = false }
                    do {
                        track = try await Task.detached { try store.importTrack(from: url) }.value
                    } catch { self.error = error.localizedDescription }
                }
            } catch { self.error = error.localizedDescription }
        }
        .confirmationDialog("Remove this project’s planned track?", isPresented: $removing, titleVisibility: .visible) {
            Button("Remove track", role: .destructive) {
                do {
                    try PlannedTrackStore(directory: directory).save(nil)
                    track = nil
                } catch { self.error = error.localizedDescription }
            }
        }
        .alert("Planned track", isPresented: Binding(get: { error != nil }, set: { if !$0 { error = nil } })) {
            Button("OK") { error = nil }
        } message: {
            Text(error ?? "")
        }
    }
}
