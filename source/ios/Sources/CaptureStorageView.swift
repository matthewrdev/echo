import EchoMobile
import SwiftUI

struct CaptureStorageView: View {
    @ObservedObject var model: CaptureViewModel
    let project: CaptureProject
    @State private var summary: CaptureStorageSummary?
    @State private var error: String?
    @State private var confirm = false
    @State private var selectedRunID: String?
    @State private var intermediatesOnly = true
    @State private var removalBytes: Int64 = 0

    var body: some View {
        List {
            if let summary {
                Section("Storage on this device") {
                    LabeledContent("Original photographs", value: "\(summary.photoCount) · \(size(summary.photoBytes))")
                    LabeledContent("Processing results", value: size(summary.resultBytes))
                    LabeledContent("Intermediate files", value: size(summary.intermediateBytes))
                    LabeledContent("Incremental cache", value: size(summary.processingCacheBytes))
                }
                Section {
                    Button("Remove all intermediate files", systemImage: "square.stack.3d.up.slash", role: .destructive)
                    {
                        prepare(run: nil, intermediate: true, bytes: summary.intermediateBytes)
                    }.disabled(summary.intermediateBytes == 0 || !model.canManageProjects)
                    Button("Delete all processing runs", systemImage: "trash", role: .destructive) {
                        prepare(
                            run: nil, intermediate: false, bytes: summary.resultBytes + summary.processingCacheBytes)
                    }.disabled(summary.runs.isEmpty || !model.canManageProjects)
                } footer: {
                    Text(
                        "Intermediate cleanup keeps each run’s final GLB, sparse review, settings and activity log. Removing all intermediates also clears the incremental cache. Detailed stage views will need a new processing run. Original photos and capture settings are retained by both actions."
                    )
                }
                Section("Saved runs") {
                    if summary.runs.isEmpty { Text("No processing files to clean up.").foregroundStyle(.secondary) }
                    ForEach(summary.runs) { usage in
                        VStack(alignment: .leading, spacing: 8) {
                            Text(usage.run.savedDate, format: .dateTime.day().month().hour().minute())
                            Text("Run \(usage.run.review.runId.prefix(8)) · \(size(usage.bytes))").font(.caption)
                                .foregroundStyle(.secondary)
                            HStack {
                                Button("Remove intermediates") {
                                    prepare(run: usage.id, intermediate: true, bytes: usage.intermediateBytes)
                                }.disabled(usage.intermediateBytes == 0 || !model.canManageProjects)
                                Spacer()
                                Button("Delete run", role: .destructive) {
                                    prepare(run: usage.id, intermediate: false, bytes: usage.bytes)
                                }.disabled(!model.canManageProjects)
                            }.font(.caption).buttonStyle(.bordered)
                        }.padding(.vertical, 4)
                    }
                }
            } else {
                ProgressView("Measuring project storage…")
            }
            if let error { Text(error).foregroundStyle(.red) }
        }
        .navigationTitle("Manage storage").navigationBarTitleDisplayMode(.inline)
        .task(id: model.revision) { await reload() }
        .confirmationDialog(
            intermediatesOnly ? "Remove intermediate files?" : "Delete processing results?",
            isPresented: $confirm, titleVisibility: .visible
        ) {
            Button(
                intermediatesOnly ? "Remove intermediate files" : "Delete results including GLBs", role: .destructive
            ) {
                do { try model.clean(project, runID: selectedRunID, intermediatesOnly: intermediatesOnly) } catch {
                    self.error = error.localizedDescription
                }
            }
        } message: {
            Text(
                "Remove \(size(removalBytes)) from \(selectedRunID == nil ? "all runs" : "this run"). \(intermediatesOnly ? "Final GLBs and sparse reviews remain available." : "These saved runs and GLBs cannot be restored without processing again.") Original photographs are kept."
            )
        }
    }

    private func prepare(run: String?, intermediate: Bool, bytes: Int64) {
        selectedRunID = run
        intermediatesOnly = intermediate
        removalBytes = bytes
        confirm = true
    }

    private func reload() async {
        let storage = model.storage
        let project = project
        do {
            summary = try await Task.detached { try storage.summary(for: project) }.value
            error = nil
        } catch { self.error = error.localizedDescription }
    }

    private func size(_ bytes: Int64) -> String { ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file) }
}
