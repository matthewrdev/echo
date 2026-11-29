import AppKit

final class ProjectTitleButton: NSButton {
    var canRename = false
    var rename: (() -> Void)?
    private var contextMenuMonitor: Any?

    init() {
        super.init(frame: .zero)
        isBordered = false
        font = .boldSystemFont(ofSize: NSFont.systemFontSize)
        lineBreakMode = .byTruncatingTail
        target = self
        action = #selector(renameProject)
    }

    required init?(coder: NSCoder) { nil }

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        stopMonitoring()
        guard window != nil else { return }
        // The native toolbar handles secondary clicks before its hosted view.
        // Intercept only clicks inside this title, leaving other toolbar menus intact.
        contextMenuMonitor = NSEvent.addLocalMonitorForEvents(matching: .rightMouseDown) { [weak self] event in
            guard let self, event.window === self.window,
                self.bounds.contains(self.convert(event.locationInWindow, from: nil))
            else { return event }
            self.rightMouseDown(with: event)
            return nil
        }
    }

    private func stopMonitoring() {
        if let contextMenuMonitor { NSEvent.removeMonitor(contextMenuMonitor) }
        contextMenuMonitor = nil
    }

    deinit {
        if let contextMenuMonitor { NSEvent.removeMonitor(contextMenuMonitor) }
    }

    override func rightMouseDown(with event: NSEvent) {
        let menu = NSMenu()
        menu.autoenablesItems = false
        let item = NSMenuItem(title: "Rename project…", action: #selector(renameProject), keyEquivalent: "")
        item.target = self
        item.isEnabled = canRename
        menu.addItem(item)
        NSMenu.popUpContextMenu(menu, with: event, for: self)
    }

    @objc private func renameProject() {
        if canRename { rename?() }
    }
}
