import AVFoundation
import EchoDiagnostics
import EchoMobile
import ImageIO
import UIKit

#if DEBUG
    import Ansight
#endif

final class CameraCaptureController: UIViewController {
    private let logger: any EchoLogging
    private let session = AVCaptureSession()
    private let output = AVCapturePhotoOutput()
    private let videoOutput = AVCaptureVideoDataOutput()
    private let previewSurface = CameraPreviewSurface()
    private(set) var latestGuidance: CaptureGuidanceResult?
    private let guidanceToggle = UIButton(type: .system)
    private let guidanceMessage = UILabel()
    private let features = CaptureFeatureOverlay()
    private let matchQuality = CaptureMatchQualityIndicator(frame: .zero)
    private let ghost = CaptureGhostOverlay(frame: .zero)
    private let ghostToggle = UIButton(type: .system)
    private var alignedGhostEnabled = false
    private let referenceImage = UIImageView()
    private var statusVersion = 0
    private var referenceVersion = 0
    private var guidance: CameraGuidanceAnalyzer?
    private var automatic = false
    private var gate = AutomaticShutter()
    private var template = CaptureTemplate.general
    private var mode = CaptureGuidanceMode.load(from: .standard)
    private var guidanceEnabled: Bool { mode == .guided }
    private let queue = DispatchQueue(label: "echo.camera")
    private let onPhoto: @Sendable (Data) -> String?
    private let location: CaptureLocationService
    private let shutter = UIButton(type: .system)
    private let message = UILabel()
    private var layer: AVCaptureVideoPreviewLayer?
    private let saveQueue = DispatchQueue(label: "echo.camera.save", qos: .userInitiated)
    private var captures: [Int64: PhotoCaptureDelegate] = [:]
    private lazy var readiness = AVCapturePhotoOutputReadinessCoordinator(photoOutput: output)
    private let zoomControl = UISegmentedControl()
    private var zooms: [CameraZoom] = []
    private var camera: AVCaptureDevice?
    private var selectedZoom = 0
    private var rotation: AVCaptureDevice.RotationCoordinator?
    private var rotationObservation: NSKeyValueObservation?
    private var visible = false

    init(location: CaptureLocationService, logger: any EchoLogging, onPhoto: @escaping @Sendable (Data) -> String?) {
        self.logger = logger
        self.onPhoto = onPhoto
        self.location = location
        super.init(nibName: nil, bundle: nil)
    }
    required init?(coder: NSCoder) { fatalError("Use init(onPhoto:)") }

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .black
        view.insertSubview(previewSurface, at: 0)
        #if DEBUG
            try? AnsightRuntime.shared.registerTool(EchoCameraDiagnosticsTool(controller: self), replaceExisting: true)
        #endif
        NotificationCenter.default.addObserver(
            self, selector: #selector(backgrounded), name: UIApplication.didEnterBackgroundNotification, object: nil)
        NotificationCenter.default.addObserver(
            self, selector: #selector(foregrounded), name: UIApplication.willEnterForegroundNotification, object: nil)
        NotificationCenter.default.addObserver(
            self, selector: #selector(cameraRuntimeError(_:)), name: AVCaptureSession.runtimeErrorNotification,
            object: session)
        NotificationCenter.default.addObserver(
            self, selector: #selector(cameraInterrupted(_:)), name: AVCaptureSession.wasInterruptedNotification,
            object: session)
        NotificationCenter.default.addObserver(
            self, selector: #selector(cameraInterruptionEnded), name: AVCaptureSession.interruptionEndedNotification,
            object: session)
        shutter.setImage(
            UIImage(systemName: "circle.inset.filled", withConfiguration: UIImage.SymbolConfiguration(pointSize: 64)),
            for: .normal)
        shutter.tintColor = .white
        shutter.accessibilityLabel = "Take photograph"
        shutter.addTarget(self, action: #selector(takePhoto), for: .touchUpInside)
        shutter.isEnabled = false
        message.text = "Opening camera…"
        message.textColor = .white
        message.numberOfLines = 0
        message.textAlignment = .center
        features.backgroundColor = .clear
        features.isUserInteractionEnabled = false
        view.addSubview(ghost)
        view.addSubview(features)
        guidanceMessage.textColor = .white
        guidanceMessage.font = .systemFont(ofSize: 12, weight: .medium)
        guidanceMessage.textAlignment = .center
        guidanceMessage.numberOfLines = 2
        guidanceMessage.layer.shadowColor = UIColor.black.cgColor
        guidanceMessage.layer.shadowOpacity = 1
        guidanceMessage.layer.shadowRadius = 4
        view.addSubview(guidanceMessage)
        guidanceToggle.configuration = .tinted()
        guidanceToggle.configuration?.baseForegroundColor = .white
        guidanceToggle.configuration?.baseBackgroundColor = .black
        guidanceToggle.configuration?.imagePlacement = .top
        guidanceToggle.configuration?.imagePadding = 3
        guidanceToggle.configuration?.titleTextAttributesTransformer = UIConfigurationTextAttributesTransformer {
            incoming in
            var attributes = incoming
            attributes.font = .systemFont(ofSize: 9, weight: .medium)
            return attributes
        }
        referenceImage.contentMode = .scaleAspectFill
        referenceImage.clipsToBounds = true
        referenceImage.layer.cornerRadius = 7
        referenceImage.layer.borderWidth = 1
        referenceImage.layer.borderColor = UIColor.white.cgColor
        referenceImage.isHidden = true
        referenceImage.accessibilityLabel = "Last captured photo"
        referenceImage.isAccessibilityElement = true
        view.addSubview(referenceImage)
        ghost.opacity = UserDefaults.standard.object(forKey: "capture-ghost-opacity") as? Double ?? 0.25
        ghostToggle.setImage(
            UIImage(
                systemName: "rectangle.on.rectangle",
                withConfiguration: UIImage.SymbolConfiguration(pointSize: 24)), for: .normal)
        ghostToggle.tintColor = .white
        ghostToggle.backgroundColor = .black.withAlphaComponent(0.2)
        ghostToggle.layer.cornerRadius = 7
        ghostToggle.isEnabled = false
        ghostToggle.accessibilityLabel = "Ghost previous photo"
        ghostToggle.accessibilityIdentifier = "capture-ghost-toggle"
        ghostToggle.addTarget(self, action: #selector(toggleGhost), for: .touchUpInside)
        updateGhostMenu()
        view.addSubview(ghostToggle)
        guidanceToggle.accessibilityIdentifier = "capture-guidance-toggle"
        guidanceToggle.showsMenuAsPrimaryAction = true
        view.addSubview(guidanceToggle)
        view.addSubview(matchQuality)
        guidance = CameraGuidanceAnalyzer(
            onPreview: { [weak self] image in
                guard let self, self.visible else { return }
                self.previewSurface.snapshot = image
            },
            onResult: { [weak self] result, aspect, version in
                guard let self, self.visible, self.guidanceEnabled, self.referenceVersion == version else { return }
                self.latestGuidance = result
                self.considerAutomaticCapture(result)
                let prompt = result?.prompt ?? "Checking overlap…"
                self.guidanceMessage.text = self.automatic ? "Auto · " + prompt : prompt
                self.features.aspect = aspect
                self.features.quality = result?.matchQuality ?? 0
                self.features.lines = result?.lines ?? []
                self.features.correspondences = result?.correspondences ?? []
                let available = result != nil && result?.state != "cooling" && result?.state != "unavailable"
                self.matchQuality.update(quality: result?.matchQuality ?? 0, available: available)
                self.guidanceToggle.configuration?.baseForegroundColor =
                    available
                    ? CaptureMatchQualityIndicator.color(result?.matchQuality ?? 0) : .systemGray
                self.ghost.update(result?.warp, aspect: aspect)
                self.ghostToggle.accessibilityValue =
                    self.alignedGhostEnabled ? (result?.warp == nil ? "Waiting for alignment" : "On") : "Off"
            })
        updateGuidance()
        zoomControl.backgroundColor = .black.withAlphaComponent(0.6)
        zoomControl.selectedSegmentTintColor = .systemYellow
        zoomControl.setTitleTextAttributes([.foregroundColor: UIColor.white], for: .normal)
        zoomControl.setTitleTextAttributes([.foregroundColor: UIColor.black], for: .selected)
        zoomControl.accessibilityIdentifier = "capture-zoom"
        zoomControl.isHidden = true
        zoomControl.addTarget(self, action: #selector(changeZoom), for: .valueChanged)
        view.addSubview(zoomControl)
        view.addSubview(shutter)
        view.addSubview(message)
        Task {
            let allowed = await AVCaptureDevice.requestAccess(for: .video)
            logger.info("camera.authorization", fields: ["allowed": String(allowed)])
            guard allowed else {
                message.text = "Allow Camera access for Echo in Settings to capture photographs."
                return
            }
            configure()
        }
    }

    override func viewWillAppear(_ animated: Bool) {
        super.viewWillAppear(animated)
        logger.info("camera.opened")
        visible = true
        location.start()
        guidance?.setEnabled(guidanceEnabled)
    }
    override func viewDidDisappear(_ animated: Bool) {
        super.viewDidDisappear(animated)
        logger.info("camera.closed")
        visible = false
        location.stop()
        guidance?.setEnabled(false)
        queue.async { [session] in session.stopRunning() }
    }
    override func viewDidLayoutSubviews() {
        super.viewDidLayoutSubviews()
        previewSurface.frame = view.bounds
        layer?.frame = previewSurface.bounds
        let safe = view.window?.safeAreaInsets ?? view.safeAreaInsets
        let landscape = view.bounds.width > view.bounds.height
        let usableWidth = view.bounds.width - safe.left - safe.right
        shutter.frame = CGRect(
            x: landscape ? view.bounds.width - safe.right - 100 : (view.bounds.width - 90) / 2,
            y: landscape ? (view.bounds.height - 90) / 2 : view.bounds.height - safe.bottom - 100,
            width: 90, height: 90)
        features.frame = view.bounds
        ghost.frame = view.bounds
        guidanceMessage.frame = CGRect(
            x: safe.left + 16,
            y: view.bounds.height - safe.bottom - (landscape ? 42 : 142),
            width: usableWidth - (landscape ? 132 : 32), height: 32)
        let zoomWidth = min(usableWidth - 32, CGFloat(zooms.count) * 56)
        zoomControl.frame = CGRect(
            x: safe.left + (usableWidth - zoomWidth) / 2,
            y: guidanceMessage.frame.minY - 48, width: zoomWidth, height: 40)
        message.font = .systemFont(ofSize: 11)
        message.frame = CGRect(x: safe.left + 16, y: safe.top + 56, width: usableWidth - 32, height: 28)
        guidanceToggle.frame = CGRect(
            x: landscape ? view.bounds.width - safe.right - 87 : safe.left + 16,
            y: view.bounds.height - safe.bottom - (landscape ? 70 : 96), width: 64, height: 60)
        referenceImage.frame = CGRect(
            x: landscape ? view.bounds.width - safe.right - 83 : view.bounds.width - safe.right - 76,
            y: landscape ? safe.top + 56 : view.bounds.height - safe.bottom - 90, width: 56, height: 56)
        ghostToggle.frame = referenceImage.frame
        matchQuality.frame = CGRect(
            x: guidanceToggle.frame.midX - 18, y: guidanceToggle.frame.minY - 10, width: 36, height: 6)
    }

    private func configure() {
        guard visible else { return }
        let preview = AVCaptureVideoPreviewLayer(session: session)
        preview.videoGravity = .resizeAspectFill
        previewSurface.layer.insertSublayer(preview, at: 0)
        layer = preview
        view.setNeedsLayout()
        queue.async { [self] in
            do {
                let types: [AVCaptureDevice.DeviceType] = [
                    .builtInTripleCamera, .builtInDualWideCamera, .builtInDualCamera, .builtInWideAngleCamera,
                ]
                guard
                    let device = types.lazy.compactMap({
                        AVCaptureDevice.default($0, for: .video, position: .back)
                    }).first
                else {
                    throw NSError(
                        domain: "EchoCamera", code: 2,
                        userInfo: [
                            NSLocalizedDescriptionKey: "A physical iPhone or iPad is required for camera capture."
                        ])
                }
                let input = try AVCaptureDeviceInput(device: device)
                session.beginConfiguration()
                session.sessionPreset = .photo
                guard session.canAddInput(input), session.canAddOutput(output) else {
                    session.commitConfiguration()
                    throw NSError(
                        domain: "EchoCamera", code: 3, userInfo: [NSLocalizedDescriptionKey: "Camera setup failed."])
                }
                session.addInput(input)
                session.addOutput(output)
                output.maxPhotoQualityPrioritization = .balanced
                videoOutput.videoSettings = [kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA]
                videoOutput.alwaysDiscardsLateVideoFrames = true
                if session.canAddOutput(videoOutput), let guidance {
                    session.addOutput(videoOutput)
                    videoOutput.setSampleBufferDelegate(guidance, queue: guidance.queue)
                }
                if output.isResponsiveCaptureSupported { output.isResponsiveCaptureEnabled = true }
                if output.isFastCapturePrioritizationSupported { output.isFastCapturePrioritizationEnabled = true }
                session.commitConfiguration()
                let presets = CameraZoom.presets(
                    hasUltraWide: device.constituentDevices.contains { $0.deviceType == .builtInUltraWideCamera },
                    switches: device.virtualDeviceSwitchOverVideoZoomFactors.map { CGFloat($0.doubleValue) },
                    range: device.minAvailableVideoZoomFactor...device.maxAvailableVideoZoomFactor)
                guard !presets.isEmpty else { throw MobileError("No camera zoom is available.") }
                let initial = presets.firstIndex { $0.magnification == 1 } ?? 0
                try device.lockForConfiguration()
                device.videoZoomFactor = presets[initial].factor
                device.unlockForConfiguration()
                session.startRunning()
                logger.info("camera.session.started")
                DispatchQueue.main.async { [self] in
                    if !visible {
                        queue.async { [session] in session.stopRunning() }
                        return
                    }
                    message.text = nil
                    camera = device
                    zooms = presets
                    for (index, zoom) in presets.enumerated() {
                        zoomControl.insertSegment(withTitle: zoom.title, at: index, animated: false)
                    }
                    zoomControl.isHidden = presets.count < 2
                    applyZoomSelection(initial, device: device)
                    view.setNeedsLayout()
                    let dimensions = CMVideoFormatDescriptionGetDimensions(device.activeFormat.formatDescription)
                    location.sensorAspectRatio = Double(dimensions.width) / Double(dimensions.height)
                    let coordinator = AVCaptureDevice.RotationCoordinator(device: device, previewLayer: preview)
                    rotation = coordinator
                    rotationObservation = coordinator.observe(
                        \.videoRotationAngleForHorizonLevelPreview, options: [.initial, .new]
                    ) { [weak self] coordinator, _ in
                        let angle = coordinator.videoRotationAngleForHorizonLevelPreview
                        DispatchQueue.main.async { self?.updatePreviewRotation(angle) }
                    }
                    readiness.delegate = self
                }
            } catch {
                logger.failure("camera.configure", error: error)
                DispatchQueue.main.async { [self] in message.text = error.localizedDescription }
            }
        }
    }

    private func applyZoomSelection(_ index: Int, device: AVCaptureDevice) {
        selectedZoom = index
        zoomControl.selectedSegmentIndex = index
        location.lensFieldOfView = zooms[index].fieldOfView(
            atMinimumZoom: Double(device.activeFormat.videoFieldOfView))
    }

    @objc private func changeZoom() {
        let index = zoomControl.selectedSegmentIndex
        guard let camera, zooms.indices.contains(index) else { return }
        do {
            try camera.lockForConfiguration()
            defer { camera.unlockForConfiguration() }
            let factor = zooms[index].factor
            guard (camera.minAvailableVideoZoomFactor...camera.maxAvailableVideoZoomFactor).contains(factor) else {
                throw MobileError("This zoom is currently unavailable.")
            }
            camera.videoZoomFactor = factor
            applyZoomSelection(index, device: camera)
        } catch {
            zoomControl.selectedSegmentIndex = selectedZoom
            showStatus(error.localizedDescription)
        }
    }

    private func updatePreviewRotation(_ angle: CGFloat) {
        guard let connection = layer?.connection, connection.isVideoRotationAngleSupported(angle) else { return }
        connection.videoRotationAngle = angle
        location.imageRotationDegrees = Double(angle)
        if let video = videoOutput.connection(with: .video), video.isVideoRotationAngleSupported(angle) {
            video.videoRotationAngle = angle
        }
    }

    @objc private func cameraRuntimeError(_ notification: Notification) {
        if automatic {
            automatic = false
            updateGuidance()
        }
        if let error = notification.userInfo?[AVCaptureSessionErrorKey] as? Error {
            logger.failure("camera.session", error: error)
        }
    }

    @objc private func cameraInterrupted(_ notification: Notification) {
        if automatic {
            automatic = false
            updateGuidance()
        }
        let reason = notification.userInfo?[AVCaptureSessionInterruptionReasonKey] as? NSNumber
        logger.record("camera.interrupted", level: .warning, fields: ["reason": reason?.stringValue ?? "unknown"])
    }

    @objc private func cameraInterruptionEnded() {
        logger.info("camera.interruptionEnded")
    }

    @objc private func backgrounded() {
        if automatic {
            automatic = false
            updateGuidance()
        }
        guidance?.setEnabled(false)
        location.stop()
    }

    @objc private func foregrounded() {
        guard visible else { return }
        location.start()
        guidance?.setEnabled(guidanceEnabled)
    }

    private func considerAutomaticCapture(_ result: CaptureGuidanceResult?) {
        guard automatic, captures.isEmpty, shutter.isEnabled, session.isRunning,
            UIApplication.shared.applicationState == .active, let camera,
            !camera.isAdjustingFocus, !camera.isAdjustingExposure
        else {
            gate = AutomaticShutter()
            return
        }
        if gate.shouldCapture(result, template: template, now: ProcessInfo.processInfo.systemUptime) {
            takePhoto()
        }
    }

    private func selectMode(_ selection: CaptureGuidanceMode) {
        if selection != .guided { automatic = false }
        mode = selection
        mode.save(to: .standard)
        updateGuidance()
    }

    private func updateGuidance() {
        gate = AutomaticShutter()
        let autoAction = UIAction(title: "Automatic shutter", state: automatic ? .on : .off) { [weak self] _ in
            guard let self else { return }
            self.automatic.toggle()
            self.selectMode(.guided)
        }
        let templates = UIMenu(
            title: "Subject · " + template.rawValue,
            children: CaptureTemplate.allCases.map { item in
                UIAction(title: item.rawValue, state: item == template ? .on : .off) { [weak self] _ in
                    self?.template = item
                    self?.selectMode(.guided)
                    self?.showStatus(item.hint)
                }
            })
        guidanceToggle.menu = UIMenu(
            title: "Capture guidance",
            children: CaptureGuidanceMode.allCases.map { choice in
                UIAction(
                    title: choice.rawValue, image: UIImage(systemName: choice.icon),
                    state: mode == choice ? .on : .off
                ) { [weak self] _ in
                    self?.selectMode(choice)
                }
            } + [autoAction, templates])
        guidanceToggle.setTitle(automatic ? "Auto" : mode.rawValue, for: .normal)
        guidanceToggle.setImage(
            UIImage(systemName: mode.icon, withConfiguration: UIImage.SymbolConfiguration(pointSize: 22)),
            for: .normal)
        guidanceToggle.configuration?.baseForegroundColor = guidanceEnabled ? .systemGray : .white
        guidanceToggle.accessibilityLabel = "Capture guidance"
        guidanceToggle.accessibilityValue = mode.rawValue
        latestGuidance = nil
        guidanceMessage.isHidden = !guidanceEnabled
        features.isHidden = !guidanceEnabled
        matchQuality.isHidden = !guidanceEnabled
        matchQuality.update(quality: 0, available: referenceVersion > 0)
        features.lines = []
        features.correspondences = []
        guidanceMessage.text = referenceVersion == 0 ? "Take a photo to start overlap guidance." : "Checking overlap…"
        updateGhost()
        guidance?.setEnabled(guidanceEnabled && visible)
    }

    @objc private func toggleGhost() {
        guard referenceImage.image != nil else { return }
        if guidanceEnabled {
            alignedGhostEnabled.toggle()
            updateGhost()
        } else {
            selectMode(mode == .ghost ? .off : .ghost)
        }
    }

    private func updateGhost() {
        let active = mode == .ghost || (guidanceEnabled && alignedGhostEnabled)
        ghost.mode = active ? mode : .off
        ghostToggle.tintColor = active ? .systemYellow : .white
        ghostToggle.accessibilityValue = active ? "On" : "Off"
        ghostToggle.accessibilityHint =
            guidanceEnabled
            ? "Tap to toggle the aligned ghost. Touch and hold to change opacity."
            : "Tap to switch between Ghost and Off. Touch and hold to change opacity."
    }

    private func updateGhostMenu() {
        ghostToggle.menu = UIMenu(
            title: "Ghost opacity",
            children: [0.15, 0.25, 0.4, 0.6].map { value in
                UIAction(title: "\(Int(value * 100))%", state: abs(ghost.opacity - value) < 0.01 ? .on : .off) {
                    [weak self] _ in
                    guard let self else { return }
                    self.ghost.opacity = value
                    UserDefaults.standard.set(value, forKey: "capture-ghost-opacity")
                    self.updateGhostMenu()
                }
            })
    }

    func seedReference(_ data: Data) {
        guard referenceVersion == 0 else { return }
        rememberReference(data, thumbnail: Self.thumbnail(data))
    }

    private func rememberReference(_ data: Data, thumbnail: CGImage?) {
        referenceVersion += 1
        matchQuality.update(quality: 0, available: true)
        features.lines = []
        features.correspondences = []
        guidanceMessage.text = "Checking overlap…"
        ghost.setReference(nil)
        referenceImage.image = nil
        referenceImage.isHidden = true
        ghostToggle.isEnabled = false
        guidance?.saveReference(data, version: referenceVersion)
        if let image = thumbnail {
            let reference = UIImage(cgImage: image)
            referenceImage.image = reference
            referenceImage.isHidden = false
            ghost.setReference(reference)
            ghostToggle.isEnabled = true
        }
    }

    private nonisolated static func thumbnail(_ data: Data) -> CGImage? {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil) else { return nil }
        return CGImageSourceCreateThumbnailAtIndex(
            source, 0,
            [
                kCGImageSourceCreateThumbnailFromImageAlways: true,
                kCGImageSourceCreateThumbnailWithTransform: true,
                kCGImageSourceThumbnailMaxPixelSize: 1024,
            ] as CFDictionary)
    }

    private func showStatus(_ text: String) {
        message.text = text
        statusVersion += 1
        let version = statusVersion
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { [weak self] in
            guard let self, self.statusVersion == version else { return }
            self.message.text = nil
        }
    }

    private func updateShutter() {
        // Bound JPEG memory even when storage can't keep up with the camera.
        shutter.isEnabled = readiness.captureReadiness == .ready && captures.count < 4
    }

    @objc private func takePhoto() {
        guard shutter.isEnabled else { return }
        gate = AutomaticShutter()
        let trace = EchoLogOperation("camera.capture", logger: logger)
        let photoLocation = location.snapshot()
        let settings = AVCapturePhotoSettings(format: [AVVideoCodecKey: AVVideoCodecType.jpeg])
        settings.photoQualityPrioritization = .balanced
        let id = settings.uniqueID
        let delegate = PhotoCaptureDelegate { [self, saveQueue, onPhoto, logger] result in
            saveQueue.async {
                switch result {
                case .success(let data):
                    let jpeg: Data
                    var attached = false
                    do {
                        jpeg = try photoLocation?.adding(to: data) ?? data
                        attached = photoLocation != nil
                    } catch {
                        logger.failure("camera.locationMetadata", error: error)
                        jpeg = data
                    }
                    let failure = onPhoto(jpeg)
                    trace.complete(fields: [
                        "bytes": String(data.count), "saved": String(failure == nil),
                        "locationAttached": String(attached),
                    ])
                    let thumbnail = failure == nil ? Self.thumbnail(jpeg) : nil
                    let savedWithLocation = attached
                    DispatchQueue.main.async { [self] in
                        if let failure {
                            if automatic {
                                automatic = false
                                updateGuidance()
                            }
                            showStatus(failure)
                        } else {
                            if visible { rememberReference(jpeg, thumbnail: thumbnail) }
                            if photoLocation == nil {
                                showStatus("Photo saved without GPS. " + location.status)
                            } else {
                                showStatus(
                                    savedWithLocation
                                        ? "Photo saved" : "Photo saved, but GPS metadata could not be attached.")
                            }
                        }
                        captures[id] = nil
                        updateShutter()
                    }
                case .failure(let error):
                    trace.fail(error)
                    DispatchQueue.main.async { [self] in
                        if automatic {
                            automatic = false
                            updateGuidance()
                        }
                        showStatus(error.localizedDescription)
                        captures[id] = nil
                        updateShutter()
                    }
                }
            }
        }
        captures[id] = delegate
        readiness.startTrackingCaptureRequest(using: settings)
        updateShutter()
        let angle = rotation?.videoRotationAngleForHorizonLevelCapture ?? 90
        queue.async { [output] in
            if let connection = output.connection(with: .video), connection.isVideoRotationAngleSupported(angle) {
                connection.videoRotationAngle = angle
            }
            output.capturePhoto(with: settings, delegate: delegate)
        }
    }
}

extension CameraCaptureController: AVCapturePhotoOutputReadinessCoordinatorDelegate {
    func readinessCoordinator(
        _ coordinator: AVCapturePhotoOutputReadinessCoordinator,
        captureReadinessDidChange captureReadiness: AVCapturePhotoOutput.CaptureReadiness
    ) {
        updateShutter()
    }
}
