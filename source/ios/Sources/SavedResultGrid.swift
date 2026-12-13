import EchoMobile
import SwiftUI

struct SavedResultGrid: View {
    let runs: [SavedDesktopReview]
    let client: DesktopReviewClient
    let reviewLibrary: FileReviewLibrary
    let canManage: Bool
    let rename: (SavedDesktopReview, String) throws -> Void
    let remove: (SavedDesktopReview, Bool) throws -> Void
    let chooseBanner: (SavedDesktopReview) throws -> Void
    var showProjectName = false
    var canChooseBanner: (SavedDesktopReview) -> Bool = { _ in true }
    @State private var selected: SavedDesktopReview?
    @State private var renaming: SavedDesktopReview?
    @State private var deleting: SavedDesktopReview?
    @State private var intermediatesOnly = false
    @State private var name = ""
    @State private var error: String?
    @State private var loadedThumbnails: Set<String> = []
    @State private var visibleThumbnails: Set<String> = []

    private var nextThumbnail: String? {
        runs.first { visibleThumbnails.contains($0.id) && !loadedThumbnails.contains($0.id) }?.id
    }

    var body: some View {
        ScrollView {
            if runs.count > 1 {
                NavigationLink {
                    SavedRunComparisonView(runs: runs)
                } label: {
                    Label("Compare saved runs", systemImage: "rectangle.split.2x1")
                }.buttonStyle(.bordered).padding(.top)
            }
            if runs.isEmpty {
                ContentUnavailableView(
                    "No saved results", systemImage: "cube",
                    description: Text("Completed reconstructions will appear here."))
            }
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 160), spacing: 12)], spacing: 12) {
                ForEach(runs) { run in
                    Button {
                        selected = run
                    } label: {
                        VStack(alignment: .leading, spacing: 8) {
                            ResultThumbnail(
                                saved: run, width: nil, height: 150, renderMissing: nextThumbnail == run.id,
                                didLoad: { loadedThumbnails.insert(run.id) })
                            if showProjectName { Text(run.review.projectName).font(.headline).lineLimit(2) }
                            Text(run.title)
                                .font(.subheadline.weight(.semibold))
                            if run.isProjectBanner {
                                Label("Project banner", systemImage: "photo.fill").font(.caption).foregroundStyle(.tint)
                            }
                            Text(run.savedDate.formatted(date: .abbreviated, time: .shortened))
                                .font(.caption).foregroundStyle(.secondary)
                            Text("\(run.review.photos.count) photos · \(run.review.runId.prefix(6))")
                                .font(.caption2).foregroundStyle(.secondary)
                        }
                        .padding(10).frame(maxWidth: .infinity, alignment: .leading)
                        .background(
                            Color(uiColor: .secondarySystemGroupedBackground), in: RoundedRectangle(cornerRadius: 16))
                    }
                    .buttonStyle(.plain).accessibilityIdentifier("saved-result-\(run.id)")
                    .contextMenu {
                        Button("Rename model", systemImage: "pencil") {
                            name = run.title
                            renaming = run
                        }.disabled(!canManage)
                        if canChooseBanner(run) {
                            Button("Use as project banner", systemImage: "photo") {
                                do { try chooseBanner(run) } catch { self.error = error.localizedDescription }
                            }
                        }
                        Button("Delete intermediate artifacts", systemImage: "square.stack.3d.up", role: .destructive) {
                            intermediatesOnly = true
                            deleting = run
                        }.disabled(!canManage)
                        Button("Delete model and artifacts", systemImage: "trash", role: .destructive) {
                            intermediatesOnly = false
                            deleting = run
                        }.disabled(!canManage)
                    }
                    .onAppear { visibleThumbnails.insert(run.id) }
                    .onDisappear { visibleThumbnails.remove(run.id) }
                }
            }.padding()
        }
        .background(Color(uiColor: .systemGroupedBackground))
        .alert("Rename model", isPresented: Binding(get: { renaming != nil }, set: { if !$0 { renaming = nil } })) {
            TextField("Model name", text: $name)
            Button("Save") {
                guard let run = renaming else { return }
                do { try rename(run, name) } catch { self.error = error.localizedDescription }
                renaming = nil
            }
            Button("Cancel", role: .cancel) { renaming = nil }
        }
        .confirmationDialog(
            intermediatesOnly ? "Delete intermediate artifacts?" : "Delete model and artifacts?",
            isPresented: Binding(get: { deleting != nil }, set: { if !$0 { deleting = nil } }),
            titleVisibility: .visible
        ) {
            Button(intermediatesOnly ? "Delete intermediates" : "Delete model and artifacts", role: .destructive) {
                guard let run = deleting else { return }
                do { try remove(run, intermediatesOnly) } catch { self.error = error.localizedDescription }
                deleting = nil
            }
        } message: {
            Text(
                intermediatesOnly
                    ? "Remove this run’s intermediate stage files. The final model and original photos are kept."
                    : "Remove this saved run, its model and stage artifacts. Original capture photos are kept.")
        }
        .alert("Saved result", isPresented: Binding(get: { error != nil }, set: { if !$0 { error = nil } })) {
            Button("OK") { error = nil }
        } message: {
            Text(error ?? "")
        }
        .fullScreenCover(item: $selected) { run in
            NavigationStack {
                SavedRunDestination(saved: run, client: client, reviewLibrary: reviewLibrary)
                    .toolbar {
                        ToolbarItem(placement: .topBarLeading) {
                            Button("Done") { selected = nil }.accessibilityIdentifier("close-saved-result")
                        }
                    }
            }
        }
    }
}
