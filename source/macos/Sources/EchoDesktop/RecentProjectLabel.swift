import SwiftUI

struct RecentProjectLabel: View {
    let project: RecentProject
    let loader: ProjectThumbnailLoader?
    @State private var image: NSImage?

    @State private var lastProcessed: Date?

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            thumbnail
            VStack(alignment: .leading, spacing: 5) {
                Text(project.name).font(.headline)
                Text(project.path).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                times.font(.caption2).foregroundStyle(.secondary)
            }
            Spacer()
            Image(systemName: "chevron.right").foregroundStyle(.tertiary)
        }
        .task(id: project.lastOpened) {
            guard let loader else { return }
            let root = ProjectFileLocation.root(URL(fileURLWithPath: project.path))
            let runs = await loader.savedRuns(root: root)
            guard !Task.isCancelled else { return }
            lastProcessed = runs.compactMap(\.lastProcessed).max()
            let loaded = await loader.load(root: root, runs: runs)
            guard !Task.isCancelled else { return }
            image = loaded
        }
    }

    private var times: Text {
        let opened = project.lastOpened.formatted(.relative(presentation: .named))
        guard let lastProcessed else { return Text("Opened \(opened)") }
        let processed = lastProcessed.formatted(.relative(presentation: .named))
        return Text("Opened \(opened) · Last processed \(processed)")
    }

    private var thumbnail: some View {
        ZStack {
            RoundedRectangle(cornerRadius: 7).fill(.quaternary)
            if let image {
                Image(nsImage: image).resizable().scaledToFit()
            } else {
                Image(systemName: "folder.fill").font(.title2).foregroundStyle(Color.accentColor)
            }
        }
        .frame(width: 88, height: 66).clipShape(RoundedRectangle(cornerRadius: 7))
        .accessibilityLabel(image == nil ? "Project folder" : "Saved mesh preview")
    }
}
