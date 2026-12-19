import EchoMobile
import SwiftUI

struct LocalAlignmentView: View {
    @ObservedObject var engine: NativeAlignmentEngine
    let project: CaptureProject
    let photos: [URL]
    let client: DesktopReviewClient
    let reviewLibrary: FileReviewLibrary
    let transfer: DesktopTransferClient
    let pairings: any DesktopPairingStore
    let library: CaptureLibrary
    let sampler: any PhotoSubsetSampling
    var fieldPreview = false
    @State private var pending: PendingProcessingJob?
    @State private var completedResult: SavedDesktopReview?
    @State private var openedRunID: String?
    @State private var selected: Set<URL> = []
    @State private var selecting = false
    @State private var selectionError: String?
    @State private var output: SharedOutput?
    @State private var boundaryCount = 0
    @State private var target = "model"
    @State private var finalRefinement = false
    @State private var lowPowerMode = ProcessInfo.processInfo.isLowPowerModeEnabled
    @State private var configuration = CaptureProcessingConfiguration()
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        NavigationStack {
            GeometryReader { geometry in
                VStack(spacing: 0) {
                    if lowPowerMode {
                        Label {
                            Text("Low Power Mode is on. Processing on this device may take longer.")
                        } icon: {
                            Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
                        }
                        .font(.caption)
                        .padding(.horizontal)
                        .padding(.vertical, 8)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(.orange.opacity(0.1))
                    }
                    Form {
                        Section {
                            NavigationLink {
                                MacConnectionView(
                                    client: transfer, pairings: pairings,
                                    linkedProjectID: try? library.outputs(in: project).baseline?.projectId
                                ) { pairing in
                                    DesktopProcessingView(pairing: pairing, client: client, library: reviewLibrary)
                                }
                                .navigationTitle("Process on Mac")
                            } label: {
                                Label("Process on Mac", systemImage: "laptopcomputer")
                            }
                            .disabled(engine.working)
                        }
                        if let pending, !engine.working {
                            Section("Interrupted processing") {
                                Button("Continue processing") {
                                    do {
                                        let photos = try pending.resolve(photos: photos, projectID: project.id)
                                        target = pending.target
                                        engine.start(
                                            project: project, photos: photos, target: pending.target,
                                            settings: pending.settings, polygon: pending.polygon,
                                            finalRefinement: pending.finalRefinement)
                                    } catch { selectionError = error.localizedDescription }
                                }.accessibilityIdentifier("continue-processing")
                                Button("Discard interrupted job", role: .destructive) {
                                    do {
                                        try engine.jobs.remove(project)
                                        self.pending = nil
                                    } catch { selectionError = error.localizedDescription }
                                }
                            }
                        }

                        if engine.captureId == project.id, engine.startedAt != nil, engine.saved == nil {
                            Section {
                                ProcessingProgressView(engine: engine, target: engine.outputTarget)
                            }
                        }
                        Section("On this device") {
                            if let output {
                                LabeledContent("Active output", value: output.name)
                                if output.filters.contains(where: { $0.enabled }) || boundaryCount > 1 {
                                    Text(
                                        "This preview uses local photos only. Filters and multiple boundaries apply on the Mac."
                                    )
                                    .font(.footnote)
                                }
                            }
                            outputPicker.disabled(engine.working)
                            Button("Select photos (\(selected.count) of \(photos.count))") { selecting = true }
                                .disabled(engine.working).accessibilityIdentifier("select-processing-photos")
                            if configuration.polygon != nil {
                                Label("GPS crop active", systemImage: "map")
                            }
                            if let selectionError { Text(selectionError).foregroundStyle(.red) }
                        }
                        Section {
                            PhoneQualitySection(settings: processingSettings, photoCount: selected.count)
                            PhoneProcessingSections(settings: processingSettings, finalRefinement: $finalRefinement)
                        }.disabled(engine.working)
                        if let saved = engine.saved, saved.review.projectId == "mobile-" + project.id.uuidString {
                            Section("Last run") {
                                NavigationLink("View " + saved.title.lowercased()) {
                                    SavedRunDestination(
                                        saved: saved, client: client, reviewLibrary: reviewLibrary)
                                }
                                DisclosureGroup("Run details") {
                                    ProcessingProgressView(engine: engine, target: engine.outputTarget)
                                }
                            }
                        }
                        if selected.count > configuration.settings.photoLimit {
                            Text("Select fewer photos or increase the photo limit.").foregroundStyle(.orange)
                        }
                        if engine.startedAt == nil && !engine.message.isEmpty {
                            Text(engine.message).accessibilityIdentifier("engine-status")
                        }

                    }
                    VStack(spacing: 8) {
                        Text("Keep Echo in the foreground during on-device processing.")
                            .font(.footnote)
                            .foregroundStyle(.secondary)
                            .multilineTextAlignment(.center)
                            .accessibilityIdentifier("processing-foreground-reminder")
                        if !engine.working {
                            Button(
                                target == "model"
                                    ? "Reconstruct model"
                                    : "Process through " + (MobilePipelineStage(rawValue: target)?.shortTitle ?? target)
                            ) {
                                do {
                                    let current = try library.processingConfiguration(in: project)
                                    engine.start(
                                        project: project, photos: photos.filter { selected.contains($0) },
                                        target: target,
                                        settings: current.settings, polygon: current.polygon,
                                        finalRefinement: finalRefinement)
                                } catch { selectionError = error.localizedDescription }
                            }
                            .disabled(
                                engine.working || selected.count < 3
                                    || selected.count > configuration.settings.photoLimit
                            )
                            .buttonStyle(.borderedProminent)
                        }
                    }
                    .padding(.horizontal)
                    .padding(.vertical, 10)
                    .frame(maxWidth: .infinity)
                    .background(.bar)
                }.frame(width: geometry.size.width, height: geometry.size.height)
            }
            .ignoresSafeArea(.keyboard, edges: .bottom)
            .navigationDestination(item: $completedResult) { saved in
                SavedRunDestination(saved: saved, client: client, reviewLibrary: reviewLibrary)
                    .toolbar { Button("Done") { dismiss() } }
            }
            .navigationTitle("Process").navigationBarTitleDisplayMode(.inline)
            .toolbar { Button("Done") { dismiss() } }
        }
        .onChange(of: target) { _, _ in saveRunOptions() }
        .onChange(of: finalRefinement) { _, _ in saveRunOptions() }
        .onChange(of: engine.working) { wasWorking, isWorking in
            if !isWorking { pending = try? engine.jobs.load(project) }
            guard wasWorking, !isWorking, engine.captureId == project.id,
                let saved = engine.saved, saved.id != openedRunID
            else { return }
            openedRunID = saved.id
            completedResult = saved
        }
        .onDisappear {
            engine.cancel(reason: "Processing stopped because the reconstruction screen was closed.")
        }
        .onAppear {
            do {
                let catalog = try library.outputs(in: project)
                output = catalog.active
                if let output {
                    boundaryCount = output.crops(in: catalog.polygons).count
                    target = catalog.targets[output.id] ?? "model"
                    finalRefinement = catalog.refinements[output.id] ?? false
                }
                if fieldPreview {
                    target = "alignment"
                    finalRefinement = false
                }
                selected = Set(try library.previewSelection(in: project))
                configuration = try library.processingConfiguration(in: project)
                pending = try engine.jobs.load(project)
            } catch {
                selectionError = error.localizedDescription
            }
        }
        .sheet(
            isPresented: $selecting,
            onDismiss: {
                do { try library.savePreviewSelection(Array(selected), in: project) } catch {
                    selectionError = error.localizedDescription
                }
            }
        ) {
            ProcessingPhotoSelectionView(
                photos: photos, selected: $selected, settings: subsetSettings, limit: configuration.settings.photoLimit,
                sampler: sampler)
        }
        .onReceive(NotificationCenter.default.publisher(for: UIApplication.didReceiveMemoryWarningNotification)) { _ in
            engine.cancel(reason: "Processing stopped after an iOS memory-pressure warning.")
        }
        .onReceive(NotificationCenter.default.publisher(for: .NSProcessInfoPowerStateDidChange)) { _ in
            lowPowerMode = ProcessInfo.processInfo.isLowPowerModeEnabled
        }
        .onChange(of: scenePhase) { _, phase in
            if phase == .active {
                lowPowerMode = ProcessInfo.processInfo.isLowPowerModeEnabled
            } else if phase == .background {
                engine.cancel(reason: "Processing stopped because Echo moved to the background.")
            }
        }
    }

    private func saveRunOptions() {
        guard !fieldPreview, let output else { return }
        do {
            var catalog = try library.outputs(in: project)
            catalog.targets[output.id] = target
            catalog.refinements[output.id] = finalRefinement
            try library.saveOutputs(catalog, in: project)
        } catch { selectionError = error.localizedDescription }
    }

    private var outputPicker: some View {
        DisclosureGroup {
            Picker("Output", selection: $target) {
                Text("Sparse preview (Alignment)").tag("alignment")
                ForEach(
                    MobilePipelineStage.allCases.filter {
                        ![.features, .matching, .alignment, .export].contains($0)
                    }
                ) { stage in
                    Text("Through " + stage.shortTitle).tag(stage.rawValue)
                }
                Text("Textured model").tag("model")
            }
            .pickerStyle(.inline)
            .labelsHidden()
        } label: {
            LabeledContent("Output", value: MobilePipelineStage(rawValue: target)?.shortTitle ?? "Textured model")
        }
    }

    private var subsetSettings: Binding<PhotoSubsetSettings> {
        Binding(
            get: { configuration.subset },
            set: { subset in
                do {
                    var current = try library.processingConfiguration(in: project)
                    current.subset = subset
                    try library.saveProcessingConfiguration(current, in: project)
                    configuration = current
                } catch { selectionError = error.localizedDescription }
            })
    }

    private var processingSettings: Binding<PhoneProcessingSettings> {
        Binding(
            get: { configuration.settings },
            set: { settings in
                do {
                    configuration = try library.saveProcessingSettings(settings, in: project)
                    selected = Set(try library.previewSelection(in: project))
                } catch { selectionError = error.localizedDescription }
            })
    }
}
