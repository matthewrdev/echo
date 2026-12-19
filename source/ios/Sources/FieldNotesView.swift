import AVFoundation
import EchoMobile
import MapKit
import SwiftUI

struct FieldNotesView: View {
    let library: CaptureLibrary
    let project: CaptureProject
    let photos: [URL]
    let located: [LocatedPhoto]
    @Environment(\.dismiss) private var dismiss
    @State private var notes: [FieldNote] = []
    @State private var loaded = false
    @State private var text = ""
    @State private var photo: URL?
    @State private var audio: Data?
    @State private var recording = false
    @State private var player: AVAudioPlayer?
    @State private var error: String?
    @Environment(\.scenePhase) private var phase

    var body: some View {
        NavigationStack {
            List {
                Section("New note") {
                    TextField("Observations", text: $text, axis: .vertical).lineLimit(2...6)
                    ScrollView(.horizontal) {
                        LazyHStack {
                            ForEach(photos.reversed(), id: \.self) { url in
                                Button {
                                    photo = photo == url ? nil : url
                                } label: {
                                    CaptureThumbnail(url: url).frame(width: 110)
                                        .overlay {
                                            if photo == url {
                                                RoundedRectangle(cornerRadius: 10).strokeBorder(
                                                    Color.accentColor, lineWidth: 4)
                                            }
                                        }
                                }.buttonStyle(.plain)
                            }
                        }
                    }
                    Text("Select a photo to attach it and its GPS position when available. Notes stay on this device.")
                        .font(.caption)
                    if audio != nil {
                        Button("Discard recording", role: .destructive) { audio = nil }
                    } else {
                        Button(recording ? "Stop recording" : "Record voice note (up to 60 s)") {
                            recording.toggle()
                        }
                    }
                    Button("Save note") { save() }
                        .disabled(
                            recording || (text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty && audio == nil))
                }.disabled(!loaded)
                if let error { Text(error).foregroundStyle(.red) }
                Section("Saved notes") {
                    ForEach(notes) { note in
                        VStack(alignment: .leading, spacing: 8) {
                            Text(note.date.formatted()).font(.caption)
                            if !note.text.isEmpty { Text(note.text) }
                            if let name = note.photoName {
                                if let url = photos.first(where: { $0.lastPathComponent == name }) {
                                    NavigationLink {
                                        PhotoDetailView(url: url)
                                    } label: {
                                        CaptureThumbnail(url: url).frame(width: 128)
                                    }
                                } else {
                                    Text("Photo unavailable").font(.caption)
                                }
                            }
                            if let latitude = note.latitude, let longitude = note.longitude {
                                let point = CLLocationCoordinate2D(latitude: latitude, longitude: longitude)
                                Map { Marker("Photo", coordinate: point) }.frame(height: 150)
                            }
                            if let data = note.audio {
                                Button("Play recording", systemImage: "play.circle") { play(data) }
                                    .buttonStyle(.borderless).disabled(recording)
                            }
                        }
                    }.onDelete { indices in
                        var remaining = notes
                        remaining.remove(atOffsets: indices)
                        persist(remaining)
                    }
                }
            }
            .navigationTitle("Field notes")
            .toolbar { Button("Done") { dismiss() } }
            .task {
                do {
                    notes = try library.fieldNotes(in: project)
                    loaded = true
                } catch { self.error = error.localizedDescription }
            }
            .task(id: recording) {
                if recording { await record() }
            }
            .onChange(of: phase) { _, phase in
                if phase == .background { recording = false }
            }
            .onDisappear {
                player?.stop()
                recording = false
            }
        }
    }

    private func save() {
        do {
            let note = try FieldNote(
                text: text, photo: photo, location: located.first { $0.url == photo }?.location, audio: audio)
            if persist([note] + notes) {
                photo = nil
                audio = nil
                text = ""
            }
        } catch { self.error = error.localizedDescription }
    }

    @discardableResult private func persist(_ values: [FieldNote]) -> Bool {
        do {
            try library.saveFieldNotes(values, in: project)
            notes = values
            error = nil
            return true
        } catch {
            self.error = error.localizedDescription
            return false
        }
    }

    private func play(_ data: Data) {
        do {
            player = try AVAudioPlayer(data: data)
            player?.play()
        } catch { self.error = error.localizedDescription }
    }

    private func record() async {
        defer { recording = false }
        guard await AVAudioApplication.requestRecordPermission() else {
            error = "Allow microphone access in Settings to record voice notes."
            return
        }
        guard !Task.isCancelled else { return }
        player?.stop()
        let session = AVAudioSession.sharedInstance()
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".m4a")
        let previousCategory = session.category
        let previousMode = session.mode
        let previousOptions = session.categoryOptions
        defer {
            try? session.setActive(false, options: .notifyOthersOnDeactivation)
            try? session.setCategory(previousCategory, mode: previousMode, options: previousOptions)
            try? FileManager.default.removeItem(at: url)
        }
        do {
            try session.setCategory(.record)
            try session.setActive(true)
            let recorder = try AVAudioRecorder(
                url: url,
                settings: [
                    AVFormatIDKey: kAudioFormatMPEG4AAC, AVSampleRateKey: 22050, AVNumberOfChannelsKey: 1,
                    AVEncoderBitRateKey: 48000,
                ])
            guard recorder.record(forDuration: 60) else { throw MobileError("Recording failed.") }
            while recorder.isRecording && !Task.isCancelled {
                try? await Task.sleep(for: .milliseconds(150))
            }
            recorder.stop()
            audio = try Data(contentsOf: url)
        } catch { self.error = error.localizedDescription }
    }
}
