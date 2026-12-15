import SwiftUI

struct ProcessingSettingsView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @State private var draft = ProcessingSettings()
    @State private var section: ProjectSettingsSection
    @State private var showCustom: Bool
    @State private var query = ""
    @State private var results: [SettingsSearchResult] = []
    @State private var selectedResult: SettingsSearchItem?
    @State private var navigationID = UUID()
    @FocusState private var searchFocused: Bool
    @AppStorage("echo.alpha.sceneGraph") private var sceneGraphEnabled = false
    private let searchIndex = SettingsSearchIndex()

    private var searching: Bool { !query.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }

    private var searchContext: SettingsSearchContext {
        SettingsSearchContext(
            matchedKeys: Set(results.filter { $0.item.section == section }.map { $0.item.targetID }),
            focusedKey: selectedResult?.targetID)
    }

    init(workspace: WorkspaceViewModel) {
        self.workspace = workspace
        _section = State(initialValue: workspace.settingsSection)
        let settings = workspace.processingSettings ?? ProcessingSettings()
        _showCustom = State(
            initialValue: workspace.settingsSection.requiresCustom
                || !ProcessingQualityPreset.allCases.contains { $0.matches(settings) })
    }

    var body: some View {
        VStack(spacing: 0) {
            searchBar.padding(.horizontal, 16).padding(.vertical, 12)
            Divider()
            HStack(spacing: 0) {
                ScrollView {
                    VStack(alignment: .leading, spacing: 5) {
                        sectionButton(.quality)
                        searchResults(in: .quality)
                        sectionButton(.sceneUnderstanding)
                        searchResults(in: .sceneUnderstanding)
                        sectionButton(.images)
                        searchResults(in: .images)
                        if showCustom || searching {
                            Divider().padding(.vertical, 6)
                            sectionButton(.general)
                            searchResults(in: .general)
                            ForEach(PipelineStage.allCases) { item in
                                sectionButton(.stage(item))
                                searchResults(in: .stage(item))
                            }
                        }
                    }.padding(12)
                }.frame(width: searching ? 280 : 220)
                Divider()
                VStack(alignment: .leading, spacing: 12) {
                    if searching {
                        Text(results.isEmpty ? "No matching settings" : matchCount(results.count))
                            .font(.callout.bold())
                            .accessibilityIdentifier("settings.search.count")
                        if results.isEmpty {
                            Text("Try a setting name or a related concept, such as trees, fill holes, or memory.")
                                .font(.caption).foregroundStyle(.secondary)
                        }
                    }
                    if let selectedResult,
                        let reason = selectedResult.unavailableReason(
                            settings: draft, sceneGraphEnabled: sceneGraphEnabled)
                    {
                        Label(reason, systemImage: "info.circle")
                            .font(.callout).foregroundStyle(.secondary)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    ScrollViewReader { proxy in
                        settingsContent
                            .id(section.id)
                            .environment(\.settingsSearch, searchContext)
                            .task(id: navigationID) {
                                guard let selectedResult else { return }
                                await Task.yield()
                                withAnimation { proxy.scrollTo(selectedResult.targetID, anchor: .center) }
                            }
                    }
                    if let current = workspace.processingSettings,
                        let changed = ProcessingImpact().firstChangedStage(from: current, to: draft)
                    {
                        Label(ProcessingImpact().warning(from: changed), systemImage: "exclamationmark.triangle.fill")
                            .font(.callout).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true)
                    }
                    Divider()
                    if section != .images {
                        HStack {
                            Text("Applies to new runs. Resuming uses saved settings.")
                                .font(.caption).foregroundStyle(.secondary)
                            Spacer()
                            Button(workspace.busy ? "Saving…" : "Save") { workspace.save(settings: draft) }
                                .buttonStyle(.borderedProminent).disabled(!workspace.canEdit)
                        }
                    }
                    if section != .images && workspace.status == "Processing settings saved." {
                        Label("Saved", systemImage: "checkmark.circle").font(.caption).foregroundStyle(.green)
                    }
                    if section != .images && workspace.status == "Processing settings reset to defaults." {
                        Label("Reset to defaults", systemImage: "checkmark.circle").font(.caption).foregroundStyle(
                            .green)
                    }
                }.padding(20).frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            }
        }
        .onChange(of: query) { _, value in
            results = searchIndex.search(value)
            if let first = results.first {
                select(first.item)
            } else {
                selectedResult = nil
            }
        }
        .onAppear {
            if let settings = workspace.processingSettings { draft = settings }
        }
    }

    private var searchBar: some View {
        HStack(spacing: 8) {
            Button {
                searchFocused = true
            } label: {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
            }
            .buttonStyle(.plain).keyboardShortcut("f")
            .help("Search all settings (⌘F)").accessibilityLabel("Focus settings search")
            TextField("Search all settings or related concepts", text: $query)
                .textFieldStyle(.plain).focused($searchFocused)
                .accessibilityIdentifier("settings.search")
                .onSubmit {
                    if let first = results.first { select(first.item) }
                }
                .onExitCommand {
                    if !query.isEmpty { query = "" } else { searchFocused = false }
                }
            if !query.isEmpty {
                Button {
                    query = ""
                } label: {
                    Image(systemName: "xmark.circle.fill").foregroundStyle(.secondary)
                }
                .buttonStyle(.plain).help("Clear search").accessibilityLabel("Clear settings search")
            }
        }
        .padding(8)
        .background(.background, in: RoundedRectangle(cornerRadius: 7))
        .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(.quaternary))
    }

    private var settingsContent: some View {
        VStack(alignment: .leading, spacing: 12) {
            if section != .quality {
                sectionHeader
            }
            switch section {
            case .quality:
                ScrollView {
                    VStack(alignment: .leading, spacing: 16) {
                        ProcessingQualityPresetPicker(settings: $draft)
                            .disabled(!workspace.canEdit)
                        Divider()
                        Toggle("Custom", isOn: $showCustom)
                            .toggleStyle(.checkbox)
                            .accessibilityIdentifier("settings.custom")
                        Text("Show detailed processing settings to adjust individual stages.")
                            .font(.caption).foregroundStyle(.secondary)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(5)
                }
            case .sceneUnderstanding:
                SceneUnderstandingSettings(settings: $draft)
                    .disabled(!workspace.canEdit)
            case .images:
                ImageSettingsView(workspace: workspace)
            case .stage(let stage):
                StageSettingsEditor(
                    stage: stage, settings: $draft, imageCount: workspace.inspection?.project.images.count ?? 0,
                    depthRangePreview: AnyView(DepthRangePreviewView(workspace: workspace, settings: draft)))
            case .general:
                ScrollView {
                    VStack(alignment: .leading, spacing: 12) {
                        ProjectResultsSettings(workspace: workspace)
                        Divider()
                        PagingSettingsEditor(settings: $draft)
                        Divider()
                        ProcessingKindEditor(settings: $draft)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(5)
                }
            }
        }
    }

    private var sectionHeader: some View {
        HStack {
            Text(section.title).font(.title2.bold())
            Spacer()
            if section == .general {
                Button("Reset to defaults") {
                    workspace.resetProcessingSettings { draft = $0 }
                }
                .disabled(!workspace.canEdit)
                .help("Restore all processing settings for this project and its artefacts to new-project defaults.")
                .accessibilityIdentifier("settings.resetDefaults")
                .modifier(SettingsSearchTarget(targetID: "resetProcessingDefaults"))
            }
        }
    }

    private func matchCount(_ count: Int) -> String {
        count == 1 ? "1 matching setting" : "\(count) matching settings"
    }

    private func select(_ item: SettingsSearchItem) {
        if item.section.requiresCustom { showCustom = true }
        section = item.section
        selectedResult = item
        navigationID = UUID()
    }

    private func sectionButton(_ item: ProjectSettingsSection) -> some View {
        let matches = results.filter { $0.item.section == item }
        return Button {
            if item.requiresCustom { showCustom = true }
            section = item
            selectedResult = nil
            if let first = matches.first { select(first.item) }
        } label: {
            HStack {
                Text(item.title).font(.callout)
                Spacer(minLength: 4)
                if searching && !matches.isEmpty {
                    Text(matches.count.formatted()).font(.caption.bold())
                        .padding(.horizontal, 6).padding(.vertical, 2)
                        .background(Color.yellow.opacity(0.3), in: Capsule())
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading).padding(10)
            .background(
                section == item
                    ? Color.accentColor.opacity(0.15)
                    : matches.isEmpty ? Color.clear : Color.yellow.opacity(0.12),
                in: RoundedRectangle(cornerRadius: 6)
            )
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(section == item ? .isSelected : [])
        .accessibilityValue(searching ? matchCount(matches.count) : "")
    }

    @ViewBuilder
    private func searchResults(in section: ProjectSettingsSection) -> some View {
        if searching {
            ForEach(results.filter { $0.item.section == section }) { result in
                Button {
                    select(result.item)
                } label: {
                    HStack(alignment: .top, spacing: 6) {
                        Image(systemName: selectedResult?.id == result.id ? "arrow.right.circle.fill" : "circle")
                            .font(.caption).foregroundStyle(.secondary)
                        Text(result.item.title).font(.caption).multilineTextAlignment(.leading)
                        Spacer(minLength: 0)
                    }
                    .padding(7)
                    .background(
                        selectedResult?.id == result.id ? Color.accentColor.opacity(0.12) : Color.clear,
                        in: RoundedRectangle(cornerRadius: 5)
                    )
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .padding(.leading, 8)
                .accessibilityLabel("\(result.item.title), \(result.item.sectionTitle)")
                .accessibilityAddTraits(selectedResult?.id == result.id ? .isSelected : [])
            }
        }
    }
}
