import AVFoundation
import EchoMobileEngine
import Foundation

/// Native handles and references live exclusively on this camera's serial analysis queue.
final class CameraGuidanceAnalyzer: NSObject, AVCaptureVideoDataOutputSampleBufferDelegate {
    let queue = DispatchQueue(label: "echo.camera.guidance", qos: .utility)
    private let onPreview: (CGImage) -> Void
    private let onResult: (CaptureGuidanceResult?, Double, Int) -> Void
    private var handle = 0
    private var referenceData: Data?
    private var referenceVersion = 0
    private var referenceReady = false
    private var enabled = false
    private var lastAnalysis = 0.0

    init(onPreview: @escaping (CGImage) -> Void, onResult: @escaping (CaptureGuidanceResult?, Double, Int) -> Void) {
        self.onPreview = onPreview
        self.onResult = onResult
    }

    deinit {
        if handle != 0 { echo_guidance_release(handle) }
    }

    func setEnabled(_ value: Bool) {
        queue.async { [self] in
            enabled = value
            if enabled { prepareReference() }
        }
    }

    func saveReference(_ data: Data, version: Int) {
        queue.async { [self] in
            referenceReady = false
            referenceData = data
            referenceVersion = version
            if enabled { prepareReference() }
        }
    }

    private func prepareReference() {
        guard let data = referenceData, let frame = CaptureGuidanceFrame(photo: data) else { return }
        if handle != 0 {
            echo_guidance_release(handle)
            handle = 0
        }
        referenceReady = analyze(frame, reference: true)
        referenceData = nil
    }

    func captureOutput(
        _ output: AVCaptureOutput, didOutput sampleBuffer: CMSampleBuffer, from connection: AVCaptureConnection
    ) {
        #if !DEBUG
            guard enabled, referenceVersion > 0 else { return }
        #endif
        let now = ProcessInfo.processInfo.systemUptime
        guard now - lastAnalysis >= 0.3 else { return }
        lastAnalysis = now
        guard let buffer = CMSampleBufferGetImageBuffer(sampleBuffer), let frame = CaptureGuidanceFrame(buffer: buffer)
        else { return }
        #if DEBUG
            if let preview = frame.preview {
                DispatchQueue.main.async { [onPreview] in onPreview(preview) }
            }
        #endif
        guard enabled, referenceVersion > 0 else { return }
        guard referenceReady else {
            let result = CaptureGuidanceResult(
                state: "unavailable", prompt: "Last photo could not be compared.",
                featureCount: 0, matchCount: 0, points: [])
            let version = referenceVersion
            DispatchQueue.main.async { [onResult] in onResult(result, 1, version) }
            return
        }
        let temperature = ProcessInfo.processInfo.thermalState
        guard temperature != .serious, temperature != .critical else {
            let result = CaptureGuidanceResult(
                state: "cooling", prompt: "Guidance paused while the phone cools.", featureCount: 0, matchCount: 0,
                points: [])
            let version = referenceVersion
            DispatchQueue.main.async { [onResult] in onResult(result, 1, version) }
            return
        }
        analyze(frame, reference: false)
    }

    @discardableResult
    private func analyze(_ frame: CaptureGuidanceFrame, reference: Bool) -> Bool {
        if handle == 0 { handle = echo_guidance_create() }
        guard handle != 0 else { return false }
        var output = [UInt8](repeating: 0, count: 32768)
        let started = ProcessInfo.processInfo.systemUptime
        let length = frame.pixels.withUnsafeBufferPointer { pixels in
            output.withUnsafeMutableBufferPointer { bytes in
                echo_guidance_analyze(
                    handle, pixels.baseAddress, Int32(frame.width), Int32(frame.height), reference ? 1 : 0,
                    bytes.baseAddress, Int32(bytes.count))
            }
        }
        guard !reference else { return length > 0 }
        var result =
            length > 0
            ? try? JSONDecoder().decode(CaptureGuidanceResult.self, from: Data(output.prefix(Int(length)))) : nil
        if result == nil {
            result = CaptureGuidanceResult(
                state: "unavailable",
                prompt: length == -2 ? "Guidance is busy. Hold steady." : "Guidance could not compare this frame.",
                featureCount: 0, matchCount: 0, points: [])
        }
        result?.previewTime = started
        result?.previewSuitable = AutomaticShutter.suitable(frame.pixels, width: frame.width, height: frame.height)
        result?.analysisMilliseconds = (ProcessInfo.processInfo.systemUptime - started) * 1000
        let version = referenceVersion
        let completed = result
        DispatchQueue.main.async { [onResult] in
            onResult(completed, Double(frame.width) / Double(frame.height), version)
        }
        return result != nil
    }
}
