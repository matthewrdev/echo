import SwiftUI

struct ArtifactProcessingTree: View {
    let artifactID: String
    @ObservedObject var workspace: WorkspaceViewModel
    @StateObject private var depthQuality: DepthStageQualityViewModel
    @State private var expandedGroups: Set<PipelineGroup> = [.images]

    @MainActor
    init(workspace: WorkspaceViewModel, artifactID: String, depthQuality: DepthStageQualityViewModel? = nil) {
        self.artifactID = artifactID
        self.workspace = workspace
        _depthQuality = StateObject(wrappedValue: depthQuality ?? DepthStageQualityViewModel())
    }

    private var isSelected: Bool { workspace.selectedArtifactID == artifactID }
    private var workingRun: RunData? {
        workspace.workingRun?.artifactID == artifactID ? workspace.workingRun : nil
    }
    private var qualityRequest: DepthStageQualityRequest? { isSelected ? workspace.depthQualityRequest : nil }

    private func select(_ stage: PipelineStage) {
        workspace.selectedArtifactID = artifactID
        workspace.showArtifact(stage)
    }

    private func settings(_ stage: PipelineStage) {
        workspace.selectedArtifactID = artifactID
        workspace.showProcessingSettings(for: stage)
    }

    private func run(_ stage: PipelineStage) {
        guard workspace.canRunArtifact(artifactID) else { return }
        workspace.selectedArtifactID = artifactID
        workspace.start(through: stage)
    }

    private var activeGroup: PipelineGroup? {
        guard let progress = workingRun?.progress, progress.phase != "checking",
            let stage = PipelineStage(rawValue: progress.stage)
        else { return nil }
        return PipelineGroup.allCases.first { $0.stages.contains(stage) }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            ForEach(PipelineGroup.allCases) { group in
                groupNode(group)
            }
        }
        .onChange(of: workspace.destination, initial: true) { _, destination in
            if isSelected, case .artifact = destination,
                let group = PipelineGroup.allCases.first(where: { $0.contains(destination) })
            {
                expandedGroups.insert(group)
            }
        }
        .onChange(of: activeGroup, initial: true) { _, group in
            if let group { expandedGroups.insert(group) }
        }
        .onChange(of: isSelected) { _, selected in
            if selected, let group = PipelineGroup.allCases.first(where: { $0.contains(workspace.destination) }) {
                expandedGroups.insert(group)
            }
        }
        .task(id: qualityRequest) {
            await depthQuality.load(qualityRequest)
        }
    }

    private func groupNode(_ group: PipelineGroup) -> some View {
        let activity = workingRun?.progress.flatMap { progress in
            group.stages.contains(where: { $0.rawValue == progress.stage }) && progress.phase != "checking"
                ? progress : nil
        }
        let outdated = isSelected && group.stages.contains { workspace.stageStatus($0) == "Out of date" }
        let saved = isSelected ? group.stages.filter { workspace.displayedRun?.artifacts[$0.rawValue] != nil }.count : 0
        let symbol =
            activity != nil
            ? "arrow.trianglehead.2.clockwise.rotate.90"
            : outdated
                ? "exclamationmark.triangle.fill"
                : saved == group.stages.count
                    ? "checkmark.circle.fill" : saved > 0 ? "circle.lefthalf.filled" : "circle"
        let selectedGroup = isSelected && group.contains(workspace.destination) && workspace.destination != .images
        let color: Color =
            activity != nil ? .accentColor : outdated ? .orange : saved == group.stages.count ? .green : .secondary
        return ArtifactTreeGroup(
            group: group,
            selected: selectedGroup,
            status: groupStatus(group, activity: activity, saved: saved, outdated: outdated),
            statusSymbol: symbol, statusColor: color, activity: activity, canRun: workspace.canRunArtifact(artifactID),
            run: { run(group.target) }, select: { select(group.target) },
            expanded: Binding(
                get: { expandedGroups.contains(group) },
                set: { expanded in
                    if expanded { expandedGroups.insert(group) } else { expandedGroups.remove(group) }
                })
        ) {
            ForEach(group.stages) { stage in
                stageNode(stage)
            }
        }
        .contextMenu {
            Button("Options…") { settings(group.target) }
            Button("Resume saved run") { workspace.resume() }
                .disabled(!isSelected || !workspace.canResume)
                .help("Keep the saved run’s settings and reuse completed work.")
            Button("Run \(group.title)") { run(group.target) }
                .disabled(!workspace.canRunArtifact(artifactID))
            Button("View \(group.target.title)") { select(group.target) }
            Button("Show artifact files") { workspace.revealArtifact(group.target) }
                .disabled(!isSelected || workspace.displayedRun?.artifacts[group.target.rawValue] == nil)
            if let first = group.stages.first {
                outputActions(from: first)
            }
        }
        .help(group.isExpandable ? group.runHelp : group.target.explanation)
    }

    private func groupStatus(_ group: PipelineGroup, activity: RunProgress?, saved: Int, outdated: Bool) -> String {
        if let activity {
            let stage = PipelineStage(rawValue: activity.stage)?.shortTitle ?? group.title
            return workspace.cancelRequested ? "Stopping · \(stage)" : "Processing · \(stage)"
        }
        if !isSelected { return "Select to view saved results" }
        if outdated { return "Out of date" }
        if !group.isExpandable { return workspace.stageStatus(group.target) }
        if saved > 0 { return "\(saved)/\(group.stages.count) stages saved" }
        return group.stages.map(\.shortTitle).joined(separator: " → ")
    }

    private func stageNode(_ stage: PipelineStage) -> some View {
        let activity = workingRun?.progress.flatMap {
            $0.stage == stage.rawValue && $0.phase != "checking" ? $0 : nil
        }
        let anotherRun = activity != nil && workingRun?.id != workspace.inspection?.run?.id
        let activityHelp =
            (anotherRun ? "Processing in the active run; the viewer shows a saved run.\n" : "")
            + (workspace.cancelRequested ? workspace.progressMessage + "\n" : "")
            + (activity?.activityDescription ?? "")
        return ArtifactTreeNode(
            title: stage.shortTitle, symbol: stage.symbol,
            selected: isSelected && workspace.destination == .artifact(stage),
            statusSymbol: activity != nil
                ? "arrow.trianglehead.2.clockwise.rotate.90" : isSelected ? workspace.stageSymbol(stage) : nil,
            statusColor: activity != nil ? .accentColor : isSelected ? workspace.stageColor(stage) : .secondary,
            statusHelp: activity != nil
                ? activityHelp : isSelected ? workspace.stageStatus(stage) : "Select to view saved results",
            statusDetail: isSelected && stage == .depth ? depthQuality.summary?.label : nil,
            statusDetailColor: depthQualityColor,
            statusDetailHelp: isSelected && stage == .depth ? depthQuality.summary?.help ?? "" : "",
            isProcessing: activity != nil,
            activity: activity, activityHelp: activityHelp,
            select: { select(stage) }
        ) {
            Text(summary(stage)).lineLimit(2)
                .help(
                    stage == .depth
                        ? depthQuality.error ?? depthQuality.summary?.help ?? stage.explanation : stage.explanation)
        }
        .contextMenu {
            Button("Options…") { settings(stage) }
            Button("View \(stage.title)") { select(stage) }
            Button("Resume saved run") { workspace.resume() }
                .disabled(!isSelected || !workspace.canResume)
                .help("Keep the saved run’s settings and reuse completed work.")
            Button("Process to \(stage.shortTitle)") { run(stage) }
                .disabled(!workspace.canRunArtifact(artifactID))
                .help("Use current project settings and reuse compatible saved work.")
            Button("Show artifact files") { workspace.revealArtifact(stage) }
                .disabled(!isSelected || workspace.displayedRun?.artifacts[stage.rawValue] == nil)
            outputActions(from: stage)
        }
    }

    @ViewBuilder
    private func outputActions(from stage: PipelineStage) -> some View {
        Divider()
        Button("Reset from \(stage.shortTitle)…") { workspace.reset(from: stage) }
            .disabled(!workspace.canEdit)
            .help("Rebuild this stage and later stages across the project on the next run. Saved runs are kept.")
        Button("Manage generated files…") { workspace.sheet = .storage }
    }

    private func summary(_ stage: PipelineStage) -> String {
        switch stage {
        case .features: return "Point & line descriptors"
        case .matching: return "Image pair correspondences"
        case .alignment:
            if isSelected, let scene = workspace.inspection?.reconstruction {
                return "\(scene.cameras.count.formatted()) cameras · \(scene.unplaced.count.formatted()) unplaced"
            }
            return "Sparse cloud & camera poses"
        case .depth:
            if isSelected, let summary = depthQuality.summary { return summary.detail }
            if isSelected && depthQuality.loading { return "Measuring depth coverage…" }
            if isSelected && depthQuality.error != nil { return "Depth coverage unavailable" }
            return "Depth & confidence maps"
        case .cloud:
            if isSelected, let cloud = workspace.inspection?.cloud {
                return "\(cloud.retainedSamples.formatted()) points"
            }
            return "Supported, coloured 3D points"
        case .fusion: return "Signed-distance volume"
        case .mesh: return "Reconstructed surface"
        case .texture: return "Textured surface & atlas"
        case .export: return "GLB model & georeference"
        }
    }

    private var depthQualityColor: Color {
        switch depthQuality.summary?.grade {
        case .empty, .poor: return .red
        case .limited, .partial: return .orange
        case .broad: return .blue
        case .strong, .dense: return .green
        case nil: return .secondary
        }
    }
}
