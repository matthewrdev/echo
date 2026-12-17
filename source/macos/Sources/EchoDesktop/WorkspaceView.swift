import EchoDrone
import SwiftUI

struct WorkspaceView: View {
    @ObservedObject var workspace: WorkspaceViewModel
    @ObservedObject var artifacts: ArtifactViewModel
    let droneImport: DroneImportViewModel
    let terrainSources: TerrainSourceLibrary
    let wirelessDroneImport: WirelessDroneImportModel
    @State private var droneSources: [DroneSource] = []
    @State private var droneRequest: DroneImportRequest?
    @State private var mountRevision = 0
    var showRuntimeInfo: () -> Void
    let canReceiveFromPhone: Bool
    let showMobileReceiver: () -> Void
    @State private var photoImportRequest: PhotoFolderImportRequest?
    @AppStorage("workspace.sidebarWidth") private var sidebarWidth = 280.0

    var body: some View {
        Group {
            if workspace.inspection == nil {
                GettingStartedView(
                    workspace: workspace, droneImport: droneActions)
            } else {
                projectWorkspace
            }
        }
        .modifier(PhotoFolderDropTarget(workspace: workspace, request: $photoImportRequest))
        .navigationTitle(workspace.inspection?.project.name ?? "Projects")
        .modifier(ProjectTitleDisplay(hasProject: workspace.inspection != nil))
        .disabled(workspace.sheet == .georeference)
        .accessibilityHidden(workspace.sheet == .georeference)
        .frame(minWidth: 1100, minHeight: 760)
        .task { await workspace.poll() }
        .task(id: mountRevision) {
            let reader = droneImport.reader
            let sources = await Task.detached(priority: .utility) { reader.mountedSources() }.value
            if !Task.isCancelled { droneSources = sources }
        }
        .onReceive(NSWorkspace.shared.notificationCenter.publisher(for: NSWorkspace.didMountNotification)) { _ in
            mountRevision += 1
        }
        .onReceive(NSWorkspace.shared.notificationCenter.publisher(for: NSWorkspace.didUnmountNotification)) { _ in
            mountRevision += 1
        }
        .sheet(item: $droneRequest, onDismiss: { mountRevision += 1 }) { request in
            if let source = request.source {
                DroneImportView(model: droneImport, source: source, workspace: workspace, target: request.target)
            } else {
                WirelessDroneImportView(
                    model: wirelessDroneImport, imports: droneImport, workspace: workspace, target: request.target
                )
                .onDisappear(perform: wirelessDroneImport.reset)
            }
        }
        .modifier(ProjectEditConfirmation(workspace: workspace, active: workspace.sheet == nil))
        .sheet(item: $workspace.newProjectRequest) { request in
            NewProjectView(workspace: workspace, request: request)
        }
        .sheet(item: standardSheet) {
            WorkspaceModal(sheet: $0, workspace: workspace, artifacts: artifacts, terrainSources: terrainSources)
                .disclosureGroupStyle(ClickableDisclosureStyle())
        }
        .overlay {
            if workspace.sheet == .georeference {
                GeoreferenceModal(workspace: workspace)
                    .disclosureGroupStyle(ClickableDisclosureStyle())
            }
        }
        .alert(
            "Echo",
            isPresented: Binding(
                get: { workspace.errorMessage != nil },
                set: { if !$0 { workspace.errorMessage = nil } })
        ) {
            Button("OK", role: .cancel) { workspace.errorMessage = nil }
        } message: {
            Text(workspace.errorMessage ?? "")
        }
    }

    private var droneActions: DroneImportEntryPoint {
        let target = workspace.inspection.map {
            DroneImportTarget(root: workspace.root, projectID: $0.project.id, name: $0.project.name)
        }
        return DroneImportEntryPoint(sources: droneSources, inProject: target != nil) { source in
            droneRequest = DroneImportRequest(source: source, target: target)
        }
    }

    private var standardSheet: Binding<WorkspaceSheet?> {
        Binding(
            get: { workspace.sheet == .georeference ? nil : workspace.sheet },
            set: { value in
                if workspace.sheet != .georeference { workspace.sheet = value }
            })
    }

    private var projectWorkspace: some View {
        PersistentSplitView(layout: .sidebar, paneLength: $sidebarWidth) {
            ProjectSidebar(workspace: workspace)
        } second: {
            VStack(spacing: 0) {
                if let warnings = workspace.inspection?.warnings, !warnings.isEmpty {
                    VStack(alignment: .leading, spacing: 6) {
                        ForEach(warnings, id: \.self) { warning in
                            Label(warning, systemImage: "exclamationmark.triangle")
                        }
                    }
                    .font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
                    .frame(maxWidth: .infinity, alignment: .leading).padding(12)
                    .background(Color.orange.opacity(0.1))
                    Divider()
                }
                if workspace.destination == .images {
                    GeometryReader { bounds in
                        ImagesView(workspace: workspace)
                            .frame(width: bounds.size.width, height: bounds.size.height, alignment: .topLeading)
                            .clipped()
                    }
                } else {
                    if workspace.destination == .overview || workspace.destination == .regionImages {
                        RegionView(workspace: workspace)
                            .id(workspace.regionIdentity)
                    } else {
                        StageWorkspaceView(workspace: workspace, artifacts: artifacts)
                    }
                }
                if workspace.showsProgress {
                    Divider()
                    GlobalProgressView(workspace: workspace)
                }
            }
            .frame(minWidth: 740, maxWidth: .infinity, maxHeight: .infinity)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .toolbar {
            WorkspaceToolbar(
                workspace: workspace, showRuntimeInfo: showRuntimeInfo,
                canReceiveFromPhone: canReceiveFromPhone, showMobileReceiver: showMobileReceiver,
                droneImport: droneActions)
        }
    }
}
