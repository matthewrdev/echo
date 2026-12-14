import CryptoKit
import EchoDiagnostics
import EchoMobile
import EchoMobileEngine
import Foundation
import UIKit

@MainActor
final class NativeAlignmentEngine: ObservableObject {
    private let logger: any EchoLogging
    private let preparer: NativePhotoPreparer
    private let library: FileReviewLibrary
    private let captures: CaptureLibrary
    let jobs: any ProcessingJobStore
    private var operation: Task<Void, Never>?
    @Published private(set) var working = false
    @Published private(set) var captureId: UUID?
    @Published private(set) var outputTarget = "model"
    @Published private(set) var message = ""
    @Published private(set) var completed = 0
    @Published private(set) var total = 0
    private var thermalPolicy = ProcessingThermalPolicy()
    @Published private(set) var dutyPercent: Int32 = 100
    @Published private(set) var stage = "preparing"
    @Published private(set) var unit = "photos"
    @Published private(set) var startedAt: Date?
    @Published private(set) var finishedAt: Date?
    @Published private(set) var activity: [ProcessingActivity] = []
    @Published private(set) var finishedStages: Set<String> = []
    @Published private(set) var stageDurations: [String: TimeInterval] = [:]
    private var stageStartedAt = Date()
    private var lastActivity = ""
    private var cancellationReason = "Processing cancelled."
    @Published private(set) var saved: SavedDesktopReview?

    init(
        preparer: NativePhotoPreparer, library: FileReviewLibrary, captures: CaptureLibrary,
        jobs: any ProcessingJobStore, logger: any EchoLogging
    ) {
        self.logger = logger
        self.preparer = preparer
        self.library = library
        self.captures = captures
        self.jobs = jobs
    }

    func start(
        project: CaptureProject, photos: [URL], target: String,
        settings: PhoneProcessingSettings = PhoneProcessingSettings(), polygon: ProcessingPolygon? = nil,
        finalRefinement: Bool = false
    ) {
        guard !working else { return }
        let settings = settings.boundedForMobileRun()
        captureId = project.id
        startedAt = nil
        finishedAt = nil
        saved = nil
        guard (3...200).contains(settings.photoLimit), photos.count >= 3, photos.count <= settings.photoLimit else {
            logger.record(
                "processing.rejected", level: .warning,
                fields: ["reason": "photoLimit", "photos": String(photos.count)])
            message = "Choose 3–\(settings.photoLimit) photos or increase the photo limit in processing settings."
            return
        }
        guard ProcessInfo.processInfo.thermalState != .serious && ProcessInfo.processInfo.thermalState != .critical
        else {
            logger.record("processing.rejected", level: .warning, fields: ["reason": "thermalState"])
            message = "Let your phone cool before starting a preview."
            return
        }
        do {
            try jobs.save(
                PendingProcessingJob(
                    projectID: project.id, photos: photos, target: target,
                    settings: settings, polygon: polygon, finalRefinement: finalRefinement), project: project)
        } catch {
            message = "Could not save the processing job: " + error.localizedDescription
            return
        }
        captureId = project.id
        outputTarget = target
        stage = "preparing"
        startedAt = Date()
        finishedAt = nil
        stageStartedAt = Date()
        finishedStages = []
        stageDurations = [:]
        activity = []
        lastActivity = ""
        cancellationReason = "Processing cancelled."
        let previousIdleTimerState = UIApplication.shared.isIdleTimerDisabled
        UIApplication.shared.isIdleTimerDisabled = true
        working = true
        saved = nil
        total = 0
        message = "Preparing reduced photographs…"
        let trace = EchoLogOperation(
            "processing.run", logger: logger,
            fields: [
                "captureId": project.id.uuidString, "photos": String(photos.count), "target": target,
            ])
        operation = Task {
            defer {
                UIApplication.shared.isIdleTimerDisabled = previousIdleTimerState
                dutyPercent = 100
                finishedAt = Date()
                working = false
                operation = nil
            }
            let directory = FileManager.default.temporaryDirectory.appendingPathComponent(
                "echo-preview-" + UUID().uuidString)
            defer { try? FileManager.default.removeItem(at: directory) }
            do {
                try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
                let preparer = self.preparer
                let preparation = Task.detached { [self] in
                    try await preparer.prepare(
                        project: project, photos: photos, directory: directory, target: target, settings: settings,
                        polygon: polygon,
                        checkpoint: { try await self.prepareCheckpoint() },
                        progress: { [weak self] completed, total in
                            Task { @MainActor in
                                guard let self, self.working, self.stage == "preparing" else { return }
                                self.completed = completed
                                self.total = total
                                self.message = "Preparing photograph \(completed) of \(total)"
                            }
                        })
                }
                var request = try await withTaskCancellationHandler {
                    try await preparation.value
                } onCancel: {
                    preparation.cancel()
                }
                try Task.checkCancellation()
                request.cacheDirectory = captures.processingCacheDirectory(for: project).path
                request.finalRefinement = finalRefinement
                try await process(request)
                try Task.checkCancellation()
                let review = try JSONDecoder().decode(
                    DesktopReview.self, from: Data(contentsOf: URL(fileURLWithPath: request.outputPath)))
                let result = try library.save(review)
                do {
                    if review.modelBytes > 0 {
                        let model = directory.appendingPathComponent("model.glb")
                        let bytes = try Data(contentsOf: model, options: .mappedIfSafe)
                        let digest = SHA256.hash(data: bytes).map { String(format: "%02x", $0) }.joined()
                        guard bytes.count == review.modelBytes, digest == review.modelSha256 else {
                            throw MobileError("The generated model did not pass its integrity check.")
                        }
                        try FileManager.default.copyItem(at: model, to: result.modelURL)
                    }
                    for photo in review.photos {
                        try FileManager.default.copyItem(
                            at: directory.appendingPathComponent(photo.id + ".jpg"), to: result.photoURL(photo))
                    }
                    let trace = directory.appendingPathComponent("performance-trace.json")
                    if FileManager.default.fileExists(atPath: trace.path) {
                        let document = try JSONDecoder().decode(
                            ReconstructionTrace.self, from: Data(contentsOf: trace, options: .mappedIfSafe))
                        try document.validate(runID: review.runId)
                        try FileManager.default.copyItem(at: trace, to: result.performanceTraceURL)
                    }
                    let stages = directory.appendingPathComponent("stages")
                    if FileManager.default.fileExists(atPath: stages.path) {
                        try FileManager.default.copyItem(
                            at: stages, to: result.directory.appendingPathComponent("stages"))
                    }
                } catch {
                    try? library.remove(result)
                    throw error
                }
                finishedStages = Set(review.completedStages ?? [])
                stageDurations[stage] = Date().timeIntervalSince(stageStartedAt)
                try? JSONEncoder().encode(activity).write(
                    to: result.directory.appendingPathComponent("activity.json"), options: .atomic)
                saved = result
                try jobs.remove(project)
                trace.complete(fields: ["modelBytes": String(review.modelBytes), "runId": review.runId])
                message =
                    review.modelBytes > 0
                    ? "Textured model saved."
                    : "\(result.title) saved."
            } catch is CancellationError {
                trace.fail(CancellationError(), fields: ["stage": stage])
                message =
                    cancellationReason
                    + " Your originals and previous results are saved. Continue this job to reuse completed cache work."
            } catch {
                trace.fail(error, fields: ["stage": stage])
                message = error.localizedDescription
            }
        }
    }

    func forgetSavedRun(project: UUID, runID: String? = nil) {
        guard !working, captureId == project, let saved,
            runID == nil || saved.id == runID
        else { return }
        self.saved = nil
        message = "Saved processing results were removed. Original photographs are retained."
    }

    func cancel(reason: String = "Processing cancelled.") {
        guard working, operation?.isCancelled != true else { return }
        logger.info("processing.cancelRequested", fields: ["stage": stage])
        cancellationReason = reason
        operation?.cancel()
    }

    private func updateThermalState() throws -> Int32 {
        let device = ProcessInfo.processInfo
        let duty = try thermalPolicy.duty(for: device.thermalState, at: device.systemUptime)
        guard duty != dutyPercent else { return duty }
        dutyPercent = duty
        logger.info(
            "processing.thermalChanged",
            fields: ["paused": String(duty == 0), "stage": stage, "dutyPercent": String(duty)])
        let description: String
        switch duty {
        case 0: description = "Pausing at the next checkpoint to cool."
        case 100: description = "Resuming full speed."
        default: description = "Processing at reduced speed to limit heat."
        }
        activity.append(ProcessingActivity(id: UUID(), date: Date(), stage: stage, message: description))
        return duty
    }

    private func prepareCheckpoint() async throws {
        var duty = try updateThermalState()
        while duty == 0 {
            try await Task.sleep(for: .milliseconds(200))
            duty = try updateThermalState()
        }
        if duty < 100 {
            try await Task.sleep(for: .milliseconds(Int(100 - duty) * 2))
        }
    }

    private func process(_ request: NativeAlignmentRequest) async throws {
        let json = try JSONEncoder().encode(request)
        let handle = json.withUnsafeBytes { bytes in
            echo_mobile_create(bytes.bindMemory(to: UInt8.self).baseAddress, Int32(bytes.count))
        }
        guard handle != 0 else { throw MobileError("The embedded Echo engine could not start this preview.") }
        var appliedDuty: Int32 = 100
        do {
            while true {
                try Task.checkCancellation()
                let duty = try updateThermalState()
                if duty != appliedDuty {
                    guard echo_mobile_set_duty(handle, duty) == 0 else {
                        throw MobileError("Could not update processing speed.")
                    }
                    appliedDuty = duty
                }
                let status = try readStatus(handle)
                report(status)
                if status.state == "completed" { break }
                if status.state != "running" { throw MobileError(status.message) }
                await pause()
            }
        } catch {
            _ = echo_mobile_cancel(handle)
            while echo_mobile_release(handle) == 1 { await pause() }
            throw error
        }
        while echo_mobile_release(handle) == 1 { await pause() }
    }

    private func report(_ status: NativeJobStatus) {
        let nextStage = status.stage.flatMap { $0.isEmpty ? nil : $0 } ?? stage
        if nextStage != stage {
            logger.info(
                "processing.stageChanged",
                fields: [
                    "previous": stage, "next": nextStage,
                    "elapsedSeconds": String(Date().timeIntervalSince(stageStartedAt)),
                ])
            stageDurations[stage] = Date().timeIntervalSince(stageStartedAt)
            finishedStages.insert(stage)
            if let index = MobilePipelineStage.allCases.firstIndex(where: { $0.rawValue == nextStage }) {
                finishedStages.formUnion(MobilePipelineStage.allCases.prefix(index).map(\.rawValue))
            }
            stageStartedAt = Date()
            stage = nextStage
        }
        message = status.message
        completed = status.completed
        total = status.total
        unit = status.unit ?? "items"
        let entry = status.message + (status.total > 0 ? " · \(status.completed)/\(status.total) \(unit)" : "")
        if entry != lastActivity {
            activity.append(ProcessingActivity(id: UUID(), date: Date(), stage: stage, message: entry))
            if activity.count > 300 { activity.removeFirst(activity.count - 300) }
            lastActivity = entry
        }
    }

    private func readStatus(_ handle: Int) throws -> NativeJobStatus {
        var bytes = [UInt8](repeating: 0, count: 65536)
        let count = bytes.withUnsafeMutableBufferPointer {
            echo_mobile_status(handle, $0.baseAddress, Int32($0.count))
        }
        guard count > 0, count <= bytes.count else { throw MobileError("The Echo engine returned an invalid status.") }
        return try JSONDecoder().decode(NativeJobStatus.self, from: Data(bytes.prefix(Int(count))))
    }

    // Cleanup must wait for native workers even when the Swift task has been cancelled.
    private func pause() async {
        await withCheckedContinuation { continuation in
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.2) { continuation.resume() }
        }
    }
}
