import SwiftUI

struct StageLogView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @Binding var expanded: Bool
    @State private var scope = ActivityLogScope.running
    @State private var followLatest = true
    @State private var showBackgroundQueries = false

    private var activityStage: PipelineStage {
        scope.stage(
            selected: workspace.selectedStage, running: workspace.isWorking ? workspace.workingRun?.progress : nil)
    }
    private var entries: [RunLogEntry] {
        workspace.logs.filter { $0.stage == activityStage.rawValue || $0.stage == "run" }
    }
    private var commands: [CLICommandInvocation] {
        workspace.commands.filter { showBackgroundQueries || !$0.isBackgroundQuery }
    }
    private var latestCommand: CLICommandInvocation? {
        workspace.commands.last { !$0.isBackgroundQuery }
    }
    private var lastID: String? { commands.last.map { "command-\($0.id)" } }

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 12) {
                Button {
                    expanded.toggle()
                } label: {
                    HStack(spacing: 6) {
                        Image(systemName: expanded ? "chevron.down" : "chevron.right")
                            .foregroundStyle(.secondary).frame(width: 12)
                        Text("\(activityStage.shortTitle) activity · full history")
                            .lineLimit(1)
                    }
                    .font(.caption.weight(.semibold))
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityValue(expanded ? "Expanded" : "Collapsed")
                Spacer(minLength: 0)
                Picker("Log history", selection: $scope) {
                    Text("Running stage").tag(ActivityLogScope.running)
                    Text("Selected stage").tag(ActivityLogScope.stage)
                    Text("CLI commands").tag(ActivityLogScope.commands)
                }.pickerStyle(.segmented).labelsHidden().frame(width: 360)
                Toggle("Auto-scroll", isOn: $followLatest).toggleStyle(.checkbox).fixedSize()
            }
            .font(.caption).controlSize(.small)
            if expanded { history }
        }
        .padding(.horizontal, 16).padding(.vertical, 8)
    }

    private var history: some View {
        VStack(alignment: .leading, spacing: 8) {
            if scope == .commands {
                Toggle("Background queries", isOn: $showBackgroundQueries).toggleStyle(.checkbox)
            }
            if scope != .commands, let latestCommand {
                CLICommandRow(invocation: latestCommand, title: "Latest CLI command")
            }
            if let error = workspace.commandLogError {
                Text("CLI history is available for this session, but could not be saved: \(error)")
                    .foregroundStyle(.orange)
            }
            if scope != .commands {
                if entries.isEmpty {
                    Text(
                        "\(workspace.stageStatus(activityStage).rawValue). Messages will appear here when this stage runs."
                    )
                    .foregroundStyle(.secondary).frame(maxHeight: .infinity, alignment: .topLeading)
                } else {
                    NativeRunLog(entries: entries, followLatest: $followLatest)
                        .frame(minHeight: 0, maxHeight: .infinity)
                }
            } else {
                commandHistory
            }
        }.font(.caption).padding(.top, 6)
    }

    private var commandHistory: some View {
        ScrollViewReader { proxy in
            ScrollView {
                LazyVStack(alignment: .leading, spacing: 5) {
                    if commands.isEmpty {
                        Text("CLI commands for this project appear here as Echo launches them.")
                            .foregroundStyle(.secondary)
                    }
                    ForEach(commands) { command in
                        CLICommandRow(invocation: command).id("command-\(command.id)")
                    }
                }
                .padding(.vertical, 6)
                .background(LogScrollPositionObserver(followLatest: $followLatest))
            }
            .frame(minHeight: 0, maxHeight: .infinity)
            .onAppear { if let lastID { proxy.scrollTo(lastID, anchor: .bottom) } }
            .onChange(of: lastID) { _, id in
                if followLatest, let id { proxy.scrollTo(id, anchor: .bottom) }
            }
            .onChange(of: followLatest) { _, follows in
                if follows, let lastID { proxy.scrollTo(lastID, anchor: .bottom) }
            }
        }
    }
}
