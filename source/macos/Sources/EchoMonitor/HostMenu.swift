import EchoJobs
import SwiftUI

struct HostMenu: View {
    @ObservedObject var model: MonitorModel
    @State private var pending: EchoHostJob?
    @State private var stop = false

    var body: some View {
        VStack(alignment: .leading, spacing: 9) {
            HStack(spacing: 6) {
                VStack(alignment: .leading, spacing: 2) {
                    Text("Echo Host").font(.headline)
                    HStack(spacing: 5) {
                        if model.working {
                            ProgressView().controlSize(.mini).frame(width: 12, height: 12)
                        } else {
                            Circle().fill(statusColor).frame(width: 7, height: 7)
                        }
                        Text(status).font(.caption).foregroundStyle(.secondary)
                    }
                }
                Spacer()
                Group {
                    action("Refresh", "arrow.clockwise") { model.command() }
                    if let host = model.host {
                        if host.running {
                            action(
                                host.paused ? "Resume queue" : "Pause queue", host.paused ? "play.fill" : "pause.fill"
                            ) {
                                model.command(["host", host.paused ? "resume" : "pause"])
                            }
                            action("Stop host", "stop.fill") { stop = true }
                                .disabled(model.jobs.contains { !$0.isFinished })
                        } else {
                            action("Start host", "play.fill") { model.command(["host", "start"]) }
                        }
                    }
                }.disabled(model.busy)
                Divider().frame(height: 16)
                action("Open Echo", "macwindow") { model.open() }
                action("Quit monitor and leave processing running", "power") { NSApplication.shared.terminate(nil) }
            }
            if let error = model.error { Text(error).foregroundStyle(.red).lineLimit(4).textSelection(.enabled) }
            Divider()
            if model.jobs.isEmpty {
                Text("No processing jobs").foregroundStyle(.secondary)
            } else {
                ViewThatFits(in: .vertical) {
                    jobList.fixedSize(horizontal: false, vertical: true)
                    ScrollView { jobList }.frame(height: 340)
                }.frame(maxHeight: 340).fixedSize(horizontal: false, vertical: true)
            }
        }
        .padding(12).frame(width: 346).controlSize(.small)
        .onAppear { model.command() }
        .alert("Stop Echo Host?", isPresented: $stop) {
            Button("Stop", role: .destructive) { model.command(["host", "stop"]) }
            Button("Keep running", role: .cancel) {}
        }
        .alert(
            "Cancel job?", isPresented: Binding(get: { pending != nil }, set: { if !$0 { pending = nil } }),
            presenting: pending
        ) { job in
            Button("Cancel job", role: .destructive) { model.command(["jobs", "cancel", job.id]) }
            Button("Keep job", role: .cancel) {}
        } message: { job in
            Text(job.project)
        }
    }

    private var status: String {
        guard let host = model.host else { return "Connecting…" }
        guard host.running else { return "Stopped" }
        if model.working { return host.paused ? "Working · Queue paused" : "Working" }
        if model.jobs.contains(where: { $0.state == "paused" }) { return "Job paused" }
        return host.paused ? "Queue paused" : "Ready"
    }

    private var statusColor: Color {
        guard let host = model.host, host.running else { return .secondary }
        return host.paused ? .orange : .green
    }

    private func action(_ title: String, _ symbol: String, perform: @escaping () -> Void) -> some View {
        Button(action: perform) {
            Image(systemName: symbol).font(.system(size: 12, weight: .medium))
                .frame(width: 22, height: 22).contentShape(Rectangle())
        }.buttonStyle(.borderless).help(title).accessibilityLabel(title)
    }

    private var jobList: some View {
        VStack(alignment: .leading, spacing: 8) {
            ForEach(model.jobs.filter { !$0.isFinished }) { job in
                VStack(alignment: .leading, spacing: 5) {
                    title(job)
                    HStack {
                        Text(job.stage?.capitalized ?? job.state.capitalized)
                        Spacer()
                        if let start = job.startDate { Text(start, style: .timer).monospacedDigit() }
                        if let bytes = job.workingSetBytes {
                            Text(ByteCountFormatter.string(fromByteCount: bytes, countStyle: .memory))
                        }
                        if let count = job.threadCount { Text("\(count) threads") }
                    }.font(.caption).foregroundStyle(.secondary)
                    if let progress = job.progress {
                        ProgressView(value: min(1, max(0, progress)))
                    }
                    if let message = job.message, !message.isEmpty {
                        Text(message).font(.caption).lineLimit(2).help(message)
                    }
                }
            }
            let recent = model.jobs.filter(\.isFinished).prefix(10)
            if !recent.isEmpty {
                if model.jobs.contains(where: { !$0.isFinished }) { Divider() }
                Text("Recent jobs").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                ForEach(recent) { job in title(job) }
            }
        }
    }

    private func title(_ job: EchoHostJob) -> some View {
        HStack(spacing: 5) {
            Text(job.projectURL.deletingPathExtension().lastPathComponent)
                .fontWeight(.medium).lineLimit(1).truncationMode(.middle).help(job.project)
            Spacer(minLength: 0)
            Text(job.state.capitalized).font(.caption).foregroundStyle(job.state == "failed" ? Color.red : .secondary)
                .help(job.message ?? job.state)
            if !job.isFinished {
                Group {
                    if job.state == "paused" {
                        action("Resume job", "play.circle") { model.command(["jobs", "resume", job.id]) }
                    } else if job.state == "running" {
                        action("Pause job", "pause.circle") { model.command(["jobs", "pause", job.id]) }
                    }
                    if job.state != "cancelling" { action("Cancel job", "xmark.circle") { pending = job } }
                }.disabled(model.busy)
            }
            action("Open project", "arrow.up.right.square") { model.open(job.projectURL) }
        }.help(job.pid.map { "PID \($0)" } ?? job.project)
    }
}
