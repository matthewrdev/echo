import EchoMobile
import SwiftUI
import VisionKit

struct DesktopPhotoImportView: View {
    @ObservedObject var model: CaptureViewModel
    let project: CaptureProject
    @Environment(\.dismiss) private var dismiss
    @State private var code = ""
    @State private var pairing: DesktopPairing?
    @State private var photos: [DesktopOriginalPhoto] = []
    @State private var selected: Set<String> = []
    @State private var captureSet = ""
    @State private var query = ""
    @State private var scanning = false
    @State private var working = false
    @State private var completed = 0
    @State private var total = 0
    @State private var message: String?
    @State private var operation: Task<Void, Never>?

    private var journalURL: URL {
        model.library.imagesDirectory(for: project).deletingLastPathComponent().appendingPathComponent(
            "desktop-import.json")
    }
    private var selectedBytes: Int64 {
        photos.filter { selected.contains($0.id) }.reduce(0) { $0 + Int64($1.bytes) }
    }
    private var visible: [DesktopOriginalPhoto] {
        photos.filter {
            (captureSet.isEmpty || $0.sets.contains(captureSet))
                && (query.isEmpty || $0.name.localizedCaseInsensitiveContains(query))
        }
    }

    var body: some View {
        NavigationStack {
            List {
                Section {
                    if let pairing {
                        Label(pairing.projectName, systemImage: "laptopcomputer")
                        Button("Refresh photos") { connect(pairing) }.disabled(working)
                        Button("Pair another project") {
                            self.pairing = nil
                            photos = []
                            selected = []
                            code = ""
                        }.disabled(working)
                    } else {
                        Text(
                            "On your Mac, open the project and choose Receive from iPhone. Keep the connection window open."
                        )
                        if DataScannerViewController.isSupported && DataScannerViewController.isAvailable {
                            Button("Scan pairing QR code", systemImage: "qrcode.viewfinder") { scanning = true }
                        }
                        TextField("Paste pairing code", text: $code, axis: .vertical)
                            .textInputAutocapitalization(.never).autocorrectionDisabled().privacySensitive()
                        Button("Connect") {
                            do {
                                connect(try JSONDecoder().decode(DesktopPairing.self, from: Data(code.utf8)))
                            } catch { message = error.localizedDescription }
                        }.disabled(code.isEmpty || working)
                    }
                }
                if pairing != nil {
                    Section {
                        Picker("Capture set", selection: $captureSet) {
                            Text("All photos").tag("")
                            ForEach(Array(Set(photos.flatMap(\.sets))).sorted(), id: \.self) { Text($0).tag($0) }
                        }
                        TextField("Find photos", text: $query)
                        Text("Selected: " + ByteCountFormatter.string(fromByteCount: selectedBytes, countStyle: .file))
                            .font(.caption)
                        if let capacity = try? journalURL.deletingLastPathComponent().resourceValues(forKeys: [
                            .volumeAvailableCapacityForImportantUsageKey
                        ]).volumeAvailableCapacityForImportantUsage {
                            Text("Available: " + ByteCountFormatter.string(fromByteCount: capacity, countStyle: .file))
                                .font(.caption)
                        }
                        HStack {
                            Button("Select all shown") { selected.formUnion(visible.filter(\.available).map(\.id)) }
                                .accessibilityIdentifier("select-all-desktop-photos")
                            Spacer()
                            Button("Clear") { selected = [] }
                                .accessibilityIdentifier("clear-desktop-photo-selection")
                        }
                        .buttonStyle(.borderless)
                    }.disabled(working)
                    Section("\(visible.count) photos") {
                        if photos.isEmpty && !working { Text("No photos in this desktop project.") }
                        ForEach(visible) { photo in
                            Button {
                                if !selected.insert(photo.id).inserted { selected.remove(photo.id) }
                            } label: {
                                HStack {
                                    if let pairing {
                                        DesktopImportThumbnail(photo: photo.id, pairing: pairing, client: model.reviews)
                                    }
                                    Image(systemName: selected.contains(photo.id) ? "checkmark.circle.fill" : "circle")
                                    VStack(alignment: .leading) {
                                        Text(photo.name).lineLimit(1)
                                        Text(
                                            photo.unavailableReason
                                                ?? ByteCountFormatter.string(
                                                    fromByteCount: Int64(photo.bytes), countStyle: .file)
                                        )
                                        .font(.caption).foregroundStyle(.secondary)
                                    }
                                }
                            }.disabled(working || !photo.available)
                        }
                    }
                }
                if let message { Text(message).font(.callout) }
            }
            .safeAreaInset(edge: .bottom) {
                if working {
                    HStack {
                        if total > 0 {
                            ProgressView(value: Double(completed), total: Double(total))
                        } else {
                            ProgressView()
                        }
                        Text(total > 0 ? "\(completed) / \(total)" : "Connecting…").monospacedDigit()
                        Button("Cancel") { operation?.cancel() }
                    }.padding().background(.bar)
                } else if pairing != nil {
                    Button("Import \(selected.count) photos", systemImage: "square.and.arrow.down") { importSelected() }
                        .buttonStyle(.borderedProminent).disabled(selected.isEmpty || !model.canManageProjects)
                        .padding().frame(maxWidth: .infinity).background(.bar)
                        .accessibilityIdentifier("import-desktop-photos")
                }
            }
            .navigationTitle("Import from Mac").navigationBarTitleDisplayMode(.inline)
            .toolbar { Button("Done") { dismiss() } }
            .sheet(isPresented: $scanning) {
                NavigationStack {
                    PairingScannerView { value in
                        code = value
                        scanning = false
                        do { connect(try JSONDecoder().decode(DesktopPairing.self, from: Data(value.utf8))) } catch {
                            message = error.localizedDescription
                        }
                    }
                    .toolbar { Button("Cancel") { scanning = false } }
                }
            }
            .onAppear {
                if pairing == nil, let linked = try? model.library.outputs(in: project).baseline,
                    let remembered = try? model.pairings.load(), remembered.matches(linkedProjectID: linked.projectId)
                {
                    connect(remembered)
                }
            }
            .onChange(of: selected) { _, _ in persistSelection() }
            .onDisappear { operation?.cancel() }
            .interactiveDismissDisabled(working)
        }
    }

    private func persistSelection() {
        guard let pairing else { return }
        do {
            try DesktopImportJournal(projectID: pairing.projectId, photos: photos.filter { selected.contains($0.id) })
                .save(to: journalURL)
        } catch { message = "Could not save import progress: " + error.localizedDescription }
    }

    private func connect(_ candidate: DesktopPairing) {
        guard !working else { return }
        working = true
        total = 0
        message = nil
        operation = Task {
            defer { working = false }
            do {
                _ = try await model.transfer.project(pairing: candidate)
                let catalog = try await model.reviews.photos(pairing: candidate)
                try Task.checkCancellation()
                try model.pairings.save(candidate)
                pairing = candidate
                photos = catalog.photos
                if let data = try? Data(contentsOf: journalURL),
                    let journal = try? JSONDecoder().decode(DesktopImportJournal.self, from: data)
                {
                    selected = journal.selection(in: catalog)
                    if !selected.isEmpty {
                        message = "Restored \(selected.count) pending imports. Tap Import to resume."
                    }
                } else {
                    selected.formIntersection(Set(photos.filter(\.available).map(\.id)))
                }
                if !photos.contains(where: { $0.sets.contains(captureSet) }) { captureSet = "" }
            } catch is CancellationError { message = "Connection cancelled." } catch {
                message = error.localizedDescription
            }
        }
    }

    private func importSelected() {
        guard let pairing, !working, model.canManageProjects else { return }
        let chosen = photos.filter { selected.contains($0.id) && $0.available }
        guard !chosen.isEmpty else { return }
        do {
            try DesktopImportJournal(projectID: pairing.projectId, photos: chosen).save(to: journalURL)
            let capacity = try journalURL.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey])
                .volumeAvailableCapacityForImportantUsage
            if let capacity, selectedBytes + 80 * 1024 * 1024 > capacity {
                throw MobileError("Not enough storage for this selection. Choose fewer photographs or free some space.")
            }
        } catch {
            message = error.localizedDescription
            return
        }
        working = true
        model.importing = true
        completed = 0
        total = chosen.count
        message = nil
        operation = Task {
            defer {
                working = false
                model.importing = false
            }
            do {
                var groups = try model.library.photoGroups(in: project)
                var existing = Set(
                    model.photos(project).map {
                        $0.deletingPathExtension().lastPathComponent.components(separatedBy: "-").last ?? ""
                    })
                for photo in chosen {
                    try Task.checkCancellation()
                    if !existing.contains(photo.sha256) {
                        let bytes = try await model.reviews.original(photo: photo, pairing: pairing)
                        try Task.checkCancellation()
                        if let failure = model.save(bytes, to: project) { throw MobileError(failure) }
                        existing.insert(photo.sha256)
                    }
                    if !photo.sets.isEmpty {
                        groups.merge(photo)
                        try model.library.savePhotoGroups(groups, in: project)
                    }
                    selected.remove(photo.id)
                    persistSelection()
                    completed += 1
                }
                message = "\(completed) photos ready in \(project.name)."
            } catch is CancellationError {
                message = "Stopped. \(completed) photos are ready; you can import the remaining selection later."
            } catch {
                message = "\(completed) photos ready. " + error.localizedDescription
            }
        }
    }
}
