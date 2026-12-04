#if ECHO_ANSIGHT
    import Ansight
    import AppKit

    @MainActor
    final class EchoAnsightScreenCapture {
        private let runtime: AnsightRuntime
        private let application: NSApplication
        private var task: Task<Void, Never>?

        init(runtime: AnsightRuntime, application: NSApplication) {
            self.runtime = runtime
            self.application = application
        }

        func start() {
            guard task == nil else { return }
            task = Task { [weak self] in
                while !Task.isCancelled {
                    guard self != nil else { return }
                    await self?.captureFrame()
                    do { try await Task.sleep(for: .seconds(2)) } catch { return }
                }
            }
        }

        deinit { task?.cancel() }

        private func captureFrame() async {
            guard runtime.hostConnectionStatus().isConnected, !application.isHidden,
                let window = application.keyWindow ?? application.mainWindow
                    ?? application.orderedWindows.first(where: { $0.isVisible }),
                window.isVisible, !window.isMiniaturized, let content = window.contentView
            else { return }
            let image: NSImage
            let target: String
            if let viewer = findViewer(in: content), viewer.bounds.width > 1, viewer.bounds.height > 1 {
                // AppKit bitmap caching omits SceneKit's Metal surface. Capture it through SceneKit itself.
                image = viewer.snapshot()
                target = "echoViewport"
            } else {
                guard let bitmap = content.bitmapImageRepForCachingDisplay(in: content.bounds) else { return }
                content.cacheDisplay(in: content.bounds, to: bitmap)
                image = NSImage(size: content.bounds.size)
                image.addRepresentation(bitmap)
                target = "appWindow"
            }
            guard let source = image.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return }
            let scale = min(1, 1600.0 / Double(source.width))
            let width = max(1, Int(Double(source.width) * scale))
            let height = max(1, Int(Double(source.height) * scale))
            guard let colourSpace = CGColorSpace(name: CGColorSpace.sRGB),
                let context = CGContext(
                    data: nil, width: width, height: height, bitsPerComponent: 8,
                    bytesPerRow: width * 4, space: colourSpace, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)
            else { return }
            context.interpolationQuality = .high
            context.draw(source, in: CGRect(x: 0, y: 0, width: width, height: height))
            guard let scaled = context.makeImage(),
                let jpeg = NSBitmapImageRep(cgImage: scaled).representation(
                    using: .jpeg, properties: [.compressionFactor: 0.8])
            else { return }
            let result = await runtime.submitScreenFrame(
                jpegData: jpeg, width: width, height: height, quality: 80,
                geometry: ScreenshotCaptureGeometry(captureTarget: target, safeAreaInsets: nil, systemUi: [:]))
            if !result.success { NSLog("Echo Ansight screenshot: %@", result.message) }
        }

        private func findViewer(in view: NSView) -> ArtifactSceneView? {
            guard !view.isHidden else { return nil }
            if let viewer = view as? ArtifactSceneView { return viewer }
            for child in view.subviews {
                if let viewer = findViewer(in: child) { return viewer }
            }
            return nil
        }
    }
#endif
