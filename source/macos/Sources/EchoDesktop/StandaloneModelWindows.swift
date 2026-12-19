import AppKit
import SwiftUI
import UniformTypeIdentifiers

@MainActor
final class StandaloneModelWindows: NSObject, NSWindowDelegate {
    private let reader: StandaloneModelReading
    private var windows: [URL: NSWindow] = [:]

    init(reader: StandaloneModelReading) {
        self.reader = reader
    }

    func chooseFile() {
        let panel = NSOpenPanel()
        panel.title = "Open GLB or Splat"
        panel.allowedContentTypes = ["glb", "splat"].compactMap { UTType(filenameExtension: $0) }
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = true
        guard panel.runModal() == .OK else { return }
        for url in panel.urls { open(url) }
    }

    func open(_ url: URL) {
        guard url.isFileURL, ["glb", "splat"].contains(url.pathExtension.lowercased()) else { return }
        let key = url.standardizedFileURL
        if let window = windows[key] {
            window.makeKeyAndOrderFront(nil)
            return
        }
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 1200, height: 800),
            styleMask: [.titled, .closable, .miniaturizable, .resizable], backing: .buffered, defer: false)
        window.title = url.lastPathComponent
        window.representedURL = key
        window.isReleasedWhenClosed = false
        window.contentMinSize = NSSize(width: 600, height: 400)
        if url.pathExtension.lowercased() == "splat" {
            window.contentView = NSHostingView(rootView: SplatViewer(url: url))
        } else {
            window.contentView = NSHostingView(rootView: StandaloneModelView(url: url, reader: reader))
        }
        window.delegate = self
        windows[key] = window
        window.center()
        window.makeKeyAndOrderFront(nil)
        NSApplication.shared.activate()
    }

    func windowWillClose(_ notification: Notification) {
        guard let window = notification.object as? NSWindow, let url = window.representedURL else { return }
        window.contentView = nil
        windows.removeValue(forKey: url)
    }
}
