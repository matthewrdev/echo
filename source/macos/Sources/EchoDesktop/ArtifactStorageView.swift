import AppKit
import SwiftUI

struct ArtifactStorageView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var query = ""
    @State private var selected: String?
    @State private var groups: [ArtifactStorageGroup] = []
    @State private var showTable = false
    @State private var collapsed: Set<String> = []

    var body: some View {
        VStack(spacing: 8) {
            HStack {
                Picker("View", selection: $showTable) {
                    Text("Usage").tag(false)
                    Text("Artifacts").tag(true)
                }
                .labelsHidden().pickerStyle(.segmented).frame(width: 190)
                Spacer()
                if showTable {
                    TextField("Find by stage, artifact ID or run ID", text: $query)
                        .textFieldStyle(.roundedBorder).frame(width: 320)
                }
            }
            if let inventory = workspace.storageInventory {
                if showTable {
                    table(groups.compactMap { $0.matching(query) })
                } else {
                    ArtifactStorageChart(groups: groups, total: inventory.bytes)
                }
            } else {
                Spacer()
            }
            Divider()
            HStack {
                if workspace.busy {
                    ProgressView().controlSize(.small)
                    Text(workspace.status).lineLimit(1)
                } else if !workspace.canEdit {
                    Text("Storage cleanup is available after processing stops.")
                }
                Spacer()
                if let inventory = workspace.storageInventory {
                    let size = ByteCountFormatter.string(fromByteCount: inventory.bytes, countStyle: .file)
                    Text(
                        "\(inventory.artifacts.count.formatted()) artifacts · \(inventory.runCount) saved runs · \(size) including temporary files"
                    )
                    .fixedSize()
                }
            }
            .font(.callout).foregroundStyle(.secondary)
        }
        .padding(.horizontal, 16).padding(.vertical, 10)
        .onReceive(workspace.$storageInventory) { inventory in
            groups = inventory.map(ArtifactStorageGroup.breakdown) ?? []
            selected = nil
        }
        .task { workspace.loadStorage() }
    }

    @ViewBuilder
    private func table(_ groups: [ArtifactStorageGroup]) -> some View {
        Table(of: StoredArtifact.self, selection: $selected) {
            TableColumn("Stage") { Text($0.stage) }.width(min: 110, ideal: 140)
            TableColumn("Artifact") {
                Text(URL(fileURLWithPath: $0.path).lastPathComponent.prefix(16)).monospaced()
            }
            TableColumn("Size") { Text(ByteCountFormatter.string(fromByteCount: $0.bytes, countStyle: .file)) }
                .width(min: 75, ideal: 95)
            TableColumn("Files") { Text($0.fileCount.formatted()) }.width(50)
            TableColumn("Saved runs") { item in
                Text(item.runs.isEmpty ? "Unused" : item.runs.map { String($0.prefix(8)) }.joined(separator: ", "))
                    .lineLimit(1).help(item.runs.joined(separator: "\n"))
            }
        } rows: {
            ForEach(groups) { group in
                Section(group.sectionTitle, isExpanded: expanded(group.id)) {
                    ForEach(group.items) { item in TableRow(item) }
                }
            }
        }
        .onChange(of: query) {
            collapsed.removeAll()
            selected = nil
        }
        .overlay {
            if groups.isEmpty {
                ContentUnavailableView(query.isEmpty ? "No artifacts" : "No matching artifacts", systemImage: "doc")
            }
        }
        if let selected, let item = groups.lazy.flatMap(\.items).first(where: { $0.id == selected }) {
            HStack {
                Text(item.path).font(.caption).textSelection(.enabled).lineLimit(1)
                Spacer()
                Button("Show in Finder", systemImage: "folder") {
                    NSWorkspace.shared.selectFile(
                        URL(fileURLWithPath: workspace.root).appendingPathComponent(item.path).path,
                        inFileViewerRootedAtPath: "")
                }
                Button("Delete artifact…", role: .destructive) {
                    workspace.prepareDeletion(kind: .artifact, artifact: item.path)
                }
                .disabled(!workspace.canEdit)
            }
        }
    }

    private func expanded(_ id: String) -> Binding<Bool> {
        Binding(
            get: { !collapsed.contains(id) },
            set: { value in
                if value {
                    collapsed.remove(id)
                } else {
                    collapsed.insert(id)
                    selected = nil
                }
            })
    }
}
