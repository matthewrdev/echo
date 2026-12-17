import EchoMobile
import SwiftUI

struct SharedProjectSyncView: View {
    @ObservedObject var model: CaptureViewModel
    let project: CaptureProject
    let pairing: DesktopPairing
    @State private var snapshot: SharedProjectSnapshot?
    private var directory: URL { model.library.imagesDirectory(for: project).deletingLastPathComponent() }
    @State private var upload = false
    @State private var download = false
    @State private var saving = false
    @State private var working = false
    @State private var status = ""
    @State private var resolutions: [String: Bool] = [:]
    @State private var conflict: SharedSettingsConflict?
    @State private var operation: Task<Void, Never>?

    var body: some View {
        Form {
            Section("Shared project") {
                Label(project.name, systemImage: "iphone")
                Label(pairing.projectName, systemImage: "laptopcomputer")
                Text(
                    "Merge settings, outputs, filters, boundaries and the planned track in both directions. If the same output changed on both devices, Echo keeps the iPhone version as a separate output. Saved runs stay on their original device."
                )
            }
            Section("Optional originals") {
                Toggle("Send missing photos to Mac", isOn: $upload)
                Toggle("Download missing photos to iPhone", isOn: $download)
            }.disabled(working)
            Section {
                if working { ProgressView() }
                if !status.isEmpty { Text(status) }
                if let operation {
                    Button("Stop sync", role: .cancel) {
                        operation.cancel()
                        status = "Stopping sync…"
                    }
                    .disabled(saving || operation.isCancelled)
                    .accessibilityIdentifier("stop-shared-project-sync")
                } else if let conflict {
                    Text(conflict.localizedDescription)
                    Button("Keep Mac values") { start(preferPhone: false) }
                    Button("Keep iPhone values") { start(preferPhone: true) }
                } else {
                    Button("Sync now", systemImage: "arrow.triangle.2.circlepath") { start() }
                        .disabled(working).accessibilityIdentifier("sync-shared-project")
                }
            }
            if let snapshot, snapshot.projectId == pairing.projectId {
                TerrainDownloadSection(
                    snapshot: snapshot, pairing: pairing, client: model.transfer, activity: model.activity,
                    store: CaptureTerrainStore(directory: directory), working: $working
                )
                .id(snapshot.revision)
            }
        }
        .onAppear { snapshot = try? model.library.outputs(in: project).baseline }
        .interactiveDismissDisabled(working)
        .onDisappear { operation?.cancel() }
    }

    private func start(preferPhone: Bool? = nil) {
        if let conflict, let preferPhone { resolutions[conflict.key] = preferPhone } else { resolutions = [:] }
        working = true
        status = "Checking project…"
        conflict = nil
        operation = model.activity.keepAwake {
            defer {
                operation = nil
                saving = false
                working = false
            }
            do {
                var local = try model.library.outputs(in: project)
                if let linked = local.baseline, linked.projectId != pairing.projectId {
                    throw MobileError("Pair with the linked Mac project, \(local.desktopName ?? linked.projectId).")
                }
                var remote = try await model.transfer.sharedProject(pairing: pairing, changes: nil)
                try Task.checkCancellation()
                if upload || download {
                    try await syncPhotos()
                    try Task.checkCancellation()
                    remote = try await model.transfer.sharedProject(pairing: pairing, changes: nil)
                }
                try Task.checkCancellation()
                let tracks = PlannedTrackStore(directory: directory)
                let track = try tracks.load()
                let merge = try SharedProjectMerge(local: local, remote: remote, track: track, resolutions: resolutions)
                if !merge.changes.isEmpty {
                    saving = true
                    status = "Saving shared settings and outputs…"
                    remote = try await model.transfer.sharedProject(pairing: pairing, changes: merge.changes)
                }
                if remote.track != track { try tracks.save(remote.track) }
                local.accept(remote, name: pairing.projectName, copies: merge.copies, pending: merge.pending)
                try model.library.saveOutputs(local, in: project)
                snapshot = remote
                model.revision += 1
                status = "Synced \(remote.outputs.count) outputs and project settings."
                if !merge.pending.isEmpty {
                    status +=
                        " Some selections are waiting for iPhone originals. Enable Send missing photos to Mac to finish."
                }
                if !merge.copies.isEmpty { status += " Kept \(merge.copies.count) iPhone copies." }
            } catch _ where Task.isCancelled {
                model.revision += 1
                status = "Sync stopped. Saved photos are kept. Tap Sync now to resume."
            } catch let error as SharedSettingsConflict {
                conflict = error
                status = ""
            } catch {
                status = error.localizedDescription
            }
        }
    }

    private func syncPhotos() async throws {
        let catalog = try await model.reviews.photos(pairing: pairing)
        try Task.checkCancellation()
        guard catalog.projectId == pairing.projectId else { throw MobileError("Pair again with the same project.") }
        let photos = try await model.photos(project)
        let hashes = Set(photos.map { String($0.deletingPathExtension().lastPathComponent.suffix(64)) })
        if upload {
            let existing = Set(catalog.photos.map(\.sha256))
            let missing = photos.filter {
                !existing.contains(String($0.deletingPathExtension().lastPathComponent.suffix(64)))
            }
            status = "Sending \(missing.count) photos…"
            try await model.transfer.upload(
                files: missing, captureSet: "\(project.name.prefix(55)) · \(project.id.uuidString.prefix(8))",
                pairing: pairing
            ) { progress in
                guard !Task.isCancelled else { return }
                status = "Sent \(progress.confirmed) of \(missing.count)"
            }
        }
        try Task.checkCancellation()
        if download {
            var groups = try model.library.photoGroups(in: project)
            for photo in catalog.photos where hashes.contains(photo.sha256) { groups.merge(photo) }
            try model.library.savePhotoGroups(groups, in: project)
            let missing = catalog.photos.filter { !hashes.contains($0.sha256) }
            for (index, photo) in missing.enumerated() {
                try Task.checkCancellation()
                status = "Downloading \(index + 1) of \(missing.count)…"
                let data = try await model.reviews.original(photo: photo, pairing: pairing)
                try Task.checkCancellation()
                _ = try await Task.detached(priority: .userInitiated) { [library = model.library, project] in
                    try library.add(data, extension: photo.extension, to: project)
                }.value
                groups.merge(photo)
                try model.library.savePhotoGroups(groups, in: project)
            }
        }
    }
}
