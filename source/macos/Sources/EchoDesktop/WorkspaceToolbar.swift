import SwiftUI

struct WorkspaceToolbar: ToolbarContent {
    @ObservedObject var workspace: WorkspaceViewModel
    var showRuntimeInfo: () -> Void
    let canReceiveFromPhone: Bool
    let showMobileReceiver: () -> Void
    let droneImport: DroneImportEntryPoint

    var body: some ToolbarContent {
        ToolbarItem(placement: .navigation) {
            Button("Back to projects", systemImage: "chevron.left") { workspace.showProjects() }
                .disabled(!workspace.canSwitchProjects)
                .help("Back to projects")
        }
        ToolbarItem(placement: .principal) {
            Text(workspace.destination.title).font(.headline)
        }
        ToolbarItem(placement: .navigation) {
            ProjectTitleView(workspace: workspace)
        }
        switch workspace.destination {
        case .images:
            ImagesToolbar(
                workspace: workspace, canReceiveFromPhone: canReceiveFromPhone,
                showMobileReceiver: showMobileReceiver, droneImport: droneImport)
        case .overview, .regionImages:
            ToolbarItem(placement: .primaryAction) {
                Button("Processing settings", systemImage: "slider.horizontal.3") { workspace.showProcessingSettings() }
                    .help("Processing settings")
            }
        case .artifact:
            ArtifactToolbar(workspace: workspace)
        }
        if #available(macOS 26.0, *) {
            ToolbarSpacer(.fixed, placement: .primaryAction)
        } else {
            ToolbarItem(placement: .primaryAction) {
                Color.clear.frame(width: 12).accessibilityHidden(true)
            }
        }
        ToolbarItemGroup(placement: .primaryAction) {
            Button("Guided reconstruction", systemImage: "list.number") { workspace.sheet = .guidedProcessing }
                .disabled(workspace.inspection == nil)
            Button("Refine a region", systemImage: "viewfinder") { workspace.sheet = .refineRegion }
                .disabled(!workspace.canEdit || workspace.displayedRun == nil)
            Button("Processing queue", systemImage: "list.bullet.rectangle") { workspace.sheet = .processingQueue }
            Button("Quality report", systemImage: "doc.text.magnifyingglass") {
                workspace.qualityReportRun = workspace.displayedRun?.id
                workspace.sheet = .qualityReport
            }.disabled(workspace.displayedRun == nil)
            Button("Runtime information", systemImage: "info.circle", action: showRuntimeInfo)
                .help("About Echo and runtime information")
            Button("Open project", systemImage: "folder.badge.plus") { workspace.openProject() }
                .disabled(!workspace.canSwitchProjects)
        }
    }
}
