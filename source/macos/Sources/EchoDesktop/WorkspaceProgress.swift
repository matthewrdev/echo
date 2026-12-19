import EchoJobs
import Foundation

struct WorkspaceProgress {
    let run: RunData?
    let workingRun: RunData?
    let hostJob: EchoHostJob?
    let status: String
    let isWorking: Bool
    let importingPhotos: Bool
    let photoImportProgress: PhotoImportProgress?
    let cancelRequested: Bool

    var title: String {
        if importingPhotos { return "Importing photos" }
        if isWorking, let stage = workingRun?.progress.flatMap({ PipelineStage(rawValue: $0.stage) }) {
            if workingRun?.progress?.phase == "checking" {
                let target = workingRun.flatMap { PipelineStage(rawValue: $0.target) }?.title ?? "next stage"
                return "Preparing \(target) · checking saved \(stage.title)"
            }
            return
                "\(stage.title) · stage \((PipelineStage.allCases.firstIndex(of: stage) ?? 0) + 1) of \(PipelineStage.allCases.count)"
        }
        if let hostJob { return "Echo Host · " + hostJob.state.capitalized }
        if isWorking { return "Working…" }
        switch run?.status {
        case "completed": return "Processing complete"
        case "failed", "needs-input": return "Processing needs attention"
        case "cancelled": return "Processing stopped · saved work retained"
        default: return "Ready to process"
        }
    }
    var message: String {
        if importingPhotos { return photoImportProgress?.detail ?? "Counting photos…" }
        if cancelRequested {
            return "Stopping… Your saved results will be kept."
        }
        if isWorking { return workingRun?.progress?.message ?? hostJob?.message ?? status }
        if run?.status == "cancelled" {
            return
                "Saved results are still available. Right-click a stage and choose Resume saved run to reuse saved work and repeat unfinished steps."
        }
        if let error = run?.error { return error }
        return run == nil
            ? "Choose a stage, then Process to that stage. Earlier stages run automatically."
            : "Choose an artifact in the workspace tree to inspect its saved output."
    }

    var activity: String {
        if importingPhotos { return title }
        if hostJob?.state == "paused" { return "Echo Host · Paused" }
        if isWorking, !cancelRequested, let title = workingRun?.progress?.stepActivityTitle {
            return title
        }
        guard isWorking, !cancelRequested, let progress = workingRun?.progress,
            let operation = progress.operation, !operation.isEmpty, progress.phase != "checking"
        else { return title }
        return operation
    }

    var detail: String {
        if importingPhotos { return photoImportProgress?.summary ?? "Counting photos…" }
        if hostJob?.state == "queued" { return "Queued on Echo Host. You can close Echo." }
        if cancelRequested { return "Stopping… Your saved results will be kept." }
        if isWorking, workingRun?.progress?.phase == "checking" {
            return
                "Validating saved checkpoints. Existing results remain available; reconstruction is reused when compatible."
        }
        if isWorking, let progress = workingRun?.progress, let counts = progress.countSummary {
            return progress.message.isEmpty ? counts : "\(progress.message)\n\(counts)"
        }
        return message
    }
}
