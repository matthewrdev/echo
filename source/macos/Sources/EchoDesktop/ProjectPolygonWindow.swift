import AppKit
import EchoMaps
import SwiftUI

@MainActor
final class ProjectPolygonWindow: NSObject, ObservableObject, NSWindowDelegate {
    @Published var draft = ProjectCatalog()
    @Published var selectedPolygonID: String?
    @Published private(set) var focusRequest = 0
    private var window: NSWindow?

    func open(workspace: WorkspaceViewModel, maps: MapboxSettings, polygonID: String? = nil) {
        guard let project = workspace.inspection?.project else { return }
        if let window {
            if let polygonID, draft.geoPolygons.contains(where: { $0.id == polygonID }) {
                selectedPolygonID = polygonID
                focusRequest += 1
            }
            window.deminiaturize(nil)
            window.makeKeyAndOrderFront(nil)
            return
        }

        draft = workspace.projectCatalog
        selectedPolygonID = polygonID ?? draft.geoPolygons.first?.id
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 960, height: 700),
            styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        window.title = "Geographic polygons — \(project.name)"
        window.isReleasedWhenClosed = false
        window.delegate = self
        window.contentView = NSHostingView(
            rootView: ProjectPolygonWindowContent(
                workspace: workspace, editor: self, projectID: project.id, revision: project.revision
            ).environmentObject(maps))
        window.contentMinSize = NSSize(width: 640, height: 540)
        window.center()
        window.setFrameAutosaveName("ProjectPolygonWindow")
        self.window = window
        window.makeKeyAndOrderFront(nil)
    }

    func close() {
        window?.close()
    }

    func windowWillClose(_ notification: Notification) {
        window?.contentView = nil
        window = nil
    }
}
