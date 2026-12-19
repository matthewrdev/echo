import Foundation

struct WorkspaceRunSnapshot {
    let runs: [RunSummary]
    let history: WorkspaceRunHistory
    let artifactRuns: [RunSummary]
    let inspection: Inspection
    let presentation: SavedArtifactPresentation?
    let workingRun: RunData?

    init(
        client: ProjectClient, selection: WorkspaceSelection, summaries: [RunSummary]?,
        cached: Inspection?, history previous: WorkspaceRunHistory?
    ) async throws {
        let root = selection.root
        async let inspected = client.inspect(root: root, run: selection.run, cached: cached)
        if let summaries {
            runs = summaries
        } else {
            runs = try await client.runs(root: root)
        }
        let current = try await inspected
        let selectedHistory = try await WorkspaceRunHistory(
            client: client, root: root, inspectedID: current.run?.id,
            summaries: runs, cached: previous)
        history = selectedHistory
        let available = (current.run.map { [$0] } ?? []) + selectedHistory.runs
        let matching = available.filter { $0.artifactID == selection.artifact }
        let matchingIDs = Set(matching.map(\.id))
        artifactRuns = runs.filter { matchingIDs.contains($0.id) }

        if selection.run != "latest" {
            inspection = current
            presentation = nil
        } else if let latest = matching.first {
            let visible = latest.id == current.run?.id ? current : try await client.inspect(root: root, run: latest.id)
            inspection = visible
            presentation = visible.run.map { SavedArtifactPresentation(root: root, current: $0, candidates: matching) }
        } else {
            inspection = Inspection(
                projectRoot: current.projectRoot, project: current.project, run: nil,
                reconstruction: nil, cloud: nil)
            presentation = nil
        }

        if let active = runs.first(where: { $0.status == "running" }) {
            workingRun = active.id == current.run?.id ? current.run : try await client.run(root: root, id: active.id)
        } else {
            workingRun = nil
        }
    }
}
