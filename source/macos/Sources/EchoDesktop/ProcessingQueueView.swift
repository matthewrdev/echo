import EchoMobile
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
                "Start the queue to send pending jobs to Echo Host. Submitted jobs keep their settings and continue after Echo closes. Changed projects require a new submission."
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
                if queue.running {
                    ProgressView("Submitting to Echo Host…").controlSize(.small)
                    Button("Pause submissions") { queue.pause() }.disabled(queue.paused)
                }
            }
            if let error = queue.error ?? queue.connectionError ?? stopError { Text(error).foregroundStyle(.red) }
            List(queue.jobs) { job in
                HStack {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("\(job.projectName) · \(job.artifactID) → \(job.target)").font(.headline)
                        Text(job.root).font(.caption).foregroundStyle(.secondary)
                        Text(job.message).font(.caption)
                        if job.status == "failed", let action = ProcessingFailureAdvice.action(for: job.message) {
                            Label(action, systemImage: "lightbulb").font(.caption)
                        }
                    }
                    Spacer()
                    Text(job.status.capitalized)
                    if job.hosted, let id = job.hostID {
                        if job.status == "running" {
                            Button("Pause") { control("pause", id: id) }
                        } else if job.status == "paused" {
                            Button("Resume") { control("resume", id: id) }
                        }
                        Button("Cancel job") { control("cancel", id: id) }.disabled(
                            ["submitting", "cancelling"].contains(job.status))
                    }
                    if ["failed", "interrupted", "cancelled"].contains(job.status) {
                        Button("Retry") { queue.retry(job.id) }
                    }
                    Button("Remove") { queue.remove(job.id) }.disabled(job.hosted || job.status == "running")
                }
            }
        }.padding(20)
    }

    private func control(_ action: String, id: String) {
        stopError = nil
        Task {
            do { try await queue.control(action, id: id) } catch { stopError = error.localizedDescription }
        }
    }
}
