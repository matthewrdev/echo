import EchoMobile
import SwiftUI

struct CaptureProjectInfoView: View {
    @ObservedObject var model: CaptureViewModel
    let project: CaptureProject
    let locationsLoaded: Bool
    let onUpdate: ([URL], [LocatedPhoto]) -> Void
    @Environment(\.dismiss) private var dismiss
    @State private var storage: CaptureStorageSummary?
    @State private var index: PhotoLocationSummary?
    @State private var working = false
    @State private var confirming = false
    @State private var status: String?
    @State private var error: String?
    @State private var storageError: String?

    var body: some View {
        NavigationStack {
            List {
                Section("Project") {
                    LabeledContent("Name", value: project.name)
                    LabeledContent("Created", value: project.created.formatted(date: .abbreviated, time: .shortened))
                    if let storage {
                        LabeledContent(
                            "Photos", value: "\(storage.photoCount.formatted()) · \(size(storage.photoBytes))")
                        LabeledContent(
                            "Results and cache", value: size(storage.resultBytes + storage.processingCacheBytes))
                    } else if let storageError {
                        Text(storageError).foregroundStyle(.red)
                    } else {
                        ProgressView("Measuring storage…")
                    }
                }
                Section("Photo location index") {
                    if !locationsLoaded {
                        ProgressView("Indexing photos…")
                    } else if let index {
                        LabeledContent("With GPS", value: index.located.formatted())
                        LabeledContent("Without GPS", value: (index.count - index.located).formatted())
                        LabeledContent("Index size", value: size(index.bytes))
                        LabeledContent(
                            "Last refresh",
                            value: index.refreshed?.formatted(date: .abbreviated, time: .standard) ?? "Never")
                    } else if error == nil {
                        Text("No index available.").foregroundStyle(.secondary)
                    }
                    if working {
                        ProgressView(status ?? "Updating…")
                    } else if let status {
                        Label(status, systemImage: "checkmark.circle").foregroundStyle(.secondary)
                    }
                    if let error { Text(error).foregroundStyle(.red) }
                }
                Section {
                    Button("Refresh index", systemImage: "arrow.clockwise") { update(rebuild: false) }
                    Button("Rebuild index", systemImage: "arrow.triangle.2.circlepath") { confirming = true }
                } footer: {
                    Text(
                        "Refresh checks for new, changed and deleted photos. Rebuild reads location data from every original again."
                    )
                }
                .disabled(working || !locationsLoaded || !model.canManageProjects)
                if let index, index.located > 0 {
                    Section("Geographic bounds") {
                        LabeledContent("Latitude", value: bounds(index.latitude))
                        LabeledContent("Longitude", value: bounds(index.longitude))
                    }.monospacedDigit()
                }
            }
            .navigationTitle("Project info").navigationBarTitleDisplayMode(.inline)
            .toolbar { Button("Done") { dismiss() }.disabled(working) }
            .confirmationDialog("Rebuild location index?", isPresented: $confirming, titleVisibility: .visible) {
                Button("Rebuild now") { update(rebuild: true) }
            } message: {
                Text(
                    "This may take a while for large projects. Original photos and processing results will stay unchanged."
                )
            }
            .task(id: locationsLoaded) {
                if locationsLoaded { await loadIndex() }
            }
            .task { await loadStorage() }
        }
        .interactiveDismissDisabled(working)
    }

    private func update(rebuild: Bool) {
        working = true
        status = rebuild ? "Rebuilding index…" : "Refreshing index…"
        error = nil
        Task {
            defer { working = false }
            do {
                let photos = try await model.photos(project)
                let locations = try await model.locationIndex.synchronize(
                    project: project.id, photos: photos, rebuild: rebuild)
                onUpdate(photos, locations)
                status = rebuild ? "Index rebuilt" : "Index refreshed"
                await loadIndex()
                await loadStorage()
            } catch {
                status = nil
                self.error = error.localizedDescription
            }
        }
    }

    private func loadIndex() async {
        do {
            index = try await model.locationIndex.summary(project: project.id)
            error = nil
        } catch {
            self.error = error.localizedDescription
        }
    }

    private func loadStorage() async {
        let service = model.storage
        let project = project
        do {
            storage = try await Task.detached { try service.summary(for: project) }.value
            storageError = nil
        } catch {
            storageError = error.localizedDescription
        }
    }

    private func bounds(_ range: ClosedRange<Double>) -> String {
        String(format: "%.5f° to %.5f°", range.lowerBound, range.upperBound)
    }

    private func size(_ bytes: Int64) -> String {
        bytes == 0 ? "0 KB" : ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file)
    }
}
