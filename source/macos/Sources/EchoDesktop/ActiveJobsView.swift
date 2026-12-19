import EchoJobs
import SwiftUI

struct ActiveJobsView: View {
    @ObservedObject var queue: ProcessingQueue
    let open: (URL) -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Active Jobs").font(.title2.bold())
                Spacer()
                Text("\(queue.activeJobs.count)").foregroundStyle(.secondary)
            }
            if let error = queue.connectionError {
                Label(error, systemImage: "exclamationmark.triangle").font(.caption).lineLimit(2)
            }
            ViewThatFits(in: .vertical) {
                rows.fixedSize(horizontal: false, vertical: true)
                ScrollView { rows }.frame(height: 210)
            }.frame(maxHeight: 210).fixedSize(horizontal: false, vertical: true)
        }
    }

    private var rows: some View {
        VStack(spacing: 8) {
            ForEach(queue.activeJobs) { job in
                Button {
                    open(job.projectURL)
                } label: {
                    VStack(alignment: .leading, spacing: 6) {
                        HStack {
                            if job.state == "running" && queue.connectionError == nil {
                                ProgressView().controlSize(.small)
                            }
                            Text(job.projectURL.deletingPathExtension().lastPathComponent)
                                .font(.headline).lineLimit(1).truncationMode(.middle)
                            Spacer()
                            Text(job.state.capitalized).foregroundStyle(.secondary)
                            Image(systemName: "chevron.right").foregroundStyle(.tertiary)
                        }
                        if let stage = job.stage, !stage.isEmpty {
                            HStack {
                                Text(stage.capitalized).fontWeight(.medium)
                                if let message = job.message { Text(message).lineLimit(1).foregroundStyle(.secondary) }
                                Spacer()
                                if let start = job.startDate { Text(start, style: .timer).monospacedDigit() }
                            }.font(.caption)
                        }
                        if let progress = job.progress {
                            ProgressView(value: min(1, max(0, progress))).controlSize(.small)
                        }
                    }.padding(12).frame(maxWidth: .infinity, alignment: .leading)
                        .background(.quaternary.opacity(0.45), in: RoundedRectangle(cornerRadius: 10))
                        .contentShape(Rectangle())
                }.buttonStyle(.plain).help("Open \(job.project)")
            }
        }
    }
}
