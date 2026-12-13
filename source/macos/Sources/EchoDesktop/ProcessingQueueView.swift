import SwiftUI

struct ProcessingQueueView: View {
    @ObservedObject var queue: ProcessingQueue
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var target = PipelineStage.export
    @State private var memoryGiB = 0
    @State private var stopError: String?

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(
                "Queue projects for sequential processing. Jobs retain their settings and stop for review if project inputs change. Keep Echo open; interrupted jobs require an explicit retry."
            )
            .foregroundStyle(.secondary)
            HStack {
                Picker("Process through", selection: $target) {
                    ForEach(PipelineStage.allCases) { Text($0.title).tag($0) }
                }
                Picker("Memory budget", selection: $memoryGiB) {
                    Text("Automatic").tag(0)
                    ForEach([4, 8, 16, 32, 64], id: \.self) { Text("\($0) GiB").tag($0) }
                }
                Button("Add current artifact") { workspace.enqueue(target: target, memoryMiB: memoryGiB * 1024) }
                    .disabled(!workspace.canRunGroups)
            }
            HStack {
                Button("Start queue") { queue.start() }.disabled(
                    queue.running || workspace.busy || workspace.activeRun != nil
                        || !queue.jobs.contains { $0.status == "pending" })
                Button("Pause after current job") { queue.pause() }.disabled(!queue.running || queue.paused)
                Button("Stop current job") {
                    Task { do { try await queue.stop() } catch { stopError = error.localizedDescription } }
                }.disabled(!queue.running)
                Text(queue.running ? (queue.paused ? "Stopping after current job" : "Processing") : "Paused")
            }
            if let error = queue.error ?? stopError { Text(error).foregroundStyle(.red) }
            List(queue.jobs) { job in
                HStack {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("\(job.projectName) · \(job.artifactID) → \(job.target)").font(.headline)
                        Text(job.root).font(.caption).foregroundStyle(.secondary)
                        Text(job.message).font(.caption)
                    }
                    Spacer()
                    Text(job.status.capitalized)
                    if ["failed", "interrupted"].contains(job.status) {
                        Button("Retry") { queue.retry(job.id) }
                    }
                    Button("Remove") { queue.remove(job.id) }.disabled(job.status == "running")
                }
            }
        }.padding(20)
    }
}
