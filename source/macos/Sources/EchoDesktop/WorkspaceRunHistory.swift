struct WorkspaceRunHistory {
    let root: String
    let inspectedID: String?
    let summaries: [RunSummary]
    let runs: [RunData]

    init(
        client: ProjectClient, root: String, inspectedID: String?, summaries: [RunSummary],
        cached: WorkspaceRunHistory?
    ) async throws {
        self.root = root
        self.inspectedID = inspectedID
        self.summaries = summaries.filter { $0.id != inspectedID && $0.status != "running" }
        if let cached, cached.root == root, cached.inspectedID == inspectedID, cached.summaries == self.summaries,
            cached.runs.count == self.summaries.count
        {
            runs = cached.runs
            return
        }
        var saved: [RunData] = []
        for summary in self.summaries {
            try Task.checkCancellation()
            if let run = try? await client.run(root: root, id: summary.id) { saved.append(run) }
        }
        try Task.checkCancellation()
        runs = saved
    }
}
