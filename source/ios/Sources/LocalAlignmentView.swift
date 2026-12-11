import EchoMobile
import SwiftUI

struct LocalAlignmentView: View {
    @ObservedObject var engine: NativeAlignmentEngine
    let project: CaptureProject
    let photos: [URL]
    let client: DesktopReviewClient
    let reviewLibrary: FileReviewLibrary
    let library: CaptureLibrary
    let sampler: any PhotoSubsetSampling
    @State private var pending: PendingProcessingJob?
    @State private var completedResult: SavedDesktopReview?
    @State private var openedRunID: String?
    @State private var selected: Set<URL> = []
    @State private var selecting = false
    @State private var selectionError: String?
    @State private var target = "model"
    @State private var finalRefinement = false
    @State private var configuration = CaptureProcessingConfiguration()
    @Environment(\.dismiss) private var dismiss
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        NavigationStack {
            Form {
                if let pending, !engine.working {
                    Section("Interrupted processing") {
                        Text(
                            "Continue with the saved photos and settings. Compatible features, matches, alignment and depth maps are reused; incomplete stages restart."
                        )
                        .font(.caption)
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

                if let saved = engine.saved, saved.review.projectId == "mobile-" + project.id.uuidString {
                    Section {
                        NavigationLink("View " + saved.title.lowercased()) {
                            SavedRunDestination(
                                saved: saved, client: client, reviewLibrary: reviewLibrary)
                        }
                    }
                }
                if engine.captureId == project.id, engine.startedAt != nil {
                    ProcessingProgressView(engine: engine, target: engine.outputTarget)
                }
                PhoneQualitySection(settings: processingSettings).disabled(engine.working)
                Section {
                    if configuration.polygon != nil {
                        Text(
                            "The saved map polygon crops fusion and meshing using GPS. All selected photos still contribute to alignment."
                        ).font(.caption)
                    }
                    Picker("Processing", selection: $finalRefinement) {
                        Text("Incremental").tag(false)
                        Text("Final refinement").tag(true)
                    }.pickerStyle(.segmented).disabled(engine.working)
                        .accessibilityIdentifier("processing-incremental-mode")
                    Text(
                        finalRefinement
                            ? "Refine all selected cameras and rebuild depth. Unchanged features and matches are reused."
                            : "Reuse saved features, matches and compatible alignment. New photos extend the alignment; camera changes rebuild depth. Each run stays separate."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    Picker("Output", selection: $target) {
                        Text("Textured model").tag("model")
                        Text("Sparse preview").tag("alignment")
                        ForEach(
                            MobilePipelineStage.allCases.filter {
                                ![.features, .matching, .alignment, .export].contains($0)
                            }
                        ) { stage in
                            Text("Through " + stage.shortTitle).tag(stage.rawValue)
                        }
                    }.disabled(engine.working)
                    Button("Select photos (\(selected.count) of \(photos.count))") { selecting = true }
                        .disabled(engine.working).accessibilityIdentifier("select-processing-photos")
                    Text(
                        "Subset sampling: \(configuration.subset.method.rawValue) · up to \(min(configuration.subset.targetCount, configuration.settings.photoLimit)) photos. Open Select photos to preview and apply."
                    )
                    .font(.caption).foregroundStyle(.secondary)
                    if let selectionError { Text(selectionError).foregroundStyle(.red) }
                }
                PhoneProcessingSections(settings: processingSettings, includesQuality: false).disabled(engine.working)
                if selected.count > configuration.settings.photoLimit {
                    Text("Select fewer photos or increase the photo limit.").foregroundStyle(.orange)
                }
                if engine.startedAt == nil && !engine.message.isEmpty {
                    Text(engine.message).accessibilityIdentifier("engine-status")
                }

            }
            .safeAreaInset(edge: .bottom) {
                if !engine.working {
                    Button(
                        target == "model"
                            ? "Reconstruct model"
                            : "Process through " + (MobilePipelineStage(rawValue: target)?.shortTitle ?? target)
                    ) {
                        do {
                            let current = try library.processingConfiguration(in: project)
                            engine.start(
                                project: project, photos: photos.filter { selected.contains($0) }, target: target,
                                settings: current.settings, polygon: current.polygon,
                                finalRefinement: finalRefinement)
                        } catch { selectionError = error.localizedDescription }
                    }
                    .disabled(
                        engine.working || selected.count < 3 || selected.count > configuration.settings.photoLimit
                    )
                    .buttonStyle(.borderedProminent).padding().frame(maxWidth: .infinity).background(.bar)
                }
            }
            .navigationDestination(item: $completedResult) { saved in
                SavedRunDestination(saved: saved, client: client, reviewLibrary: reviewLibrary)
                    .toolbar { Button("Done") { dismiss() } }
            }
            .navigationTitle("Process on iPhone").navigationBarTitleDisplayMode(.inline)
            .toolbar { Button("Done") { dismiss() } }
        }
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
        .onChange(of: scenePhase) { _, phase in
            if phase == .background {
                engine.cancel(reason: "Processing stopped because Echo moved to the background.")
            }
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
