import EchoMobile
import SceneKit

final class ModelRenderingProfiler: NSObject, ObservableObject, SCNSceneRendererDelegate {
    @Published var showStatistics = false
    @Published private(set) var recording = false
    @Published private(set) var samples: [RenderingFrameSample] = []
    private let lock = NSLock()
    private var capturing = false
    private var startTime: Double = 0
    private var frameStart: Double = 0
    private var previousFrame: Double = 0
    private var interval: Double = 0
    private var captured: [RenderingFrameSample] = []

    func start() {
        lock.lock()
        captured.removeAll(keepingCapacity: true)
        startTime = CACurrentMediaTime()
        frameStart = 0
        previousFrame = 0
        capturing = true
        lock.unlock()
        samples = []
        showStatistics = true
        recording = true
    }

    func stop() {
        lock.lock()
        capturing = false
        let result = captured
        lock.unlock()
        samples = result
        recording = false
    }

    func renderer(_ renderer: SCNSceneRenderer, willRenderScene scene: SCNScene, atTime time: TimeInterval) {
        lock.lock()
        defer { lock.unlock() }
        guard capturing else { return }
        frameStart = CACurrentMediaTime()
        interval = previousFrame == 0 ? 0 : (frameStart - previousFrame) * 1000
        previousFrame = frameStart
    }

    func renderer(_ renderer: SCNSceneRenderer, didRenderScene scene: SCNScene, atTime time: TimeInterval) {
        let end = CACurrentMediaTime()
        lock.lock()
        guard capturing, frameStart > 0 else {
            lock.unlock()
            return
        }
        captured.append(
            RenderingFrameSample(
                elapsedSeconds: frameStart - startTime, frameIntervalMilliseconds: interval,
                cpuSubmissionMilliseconds: max(0, end - frameStart) * 1000))
        frameStart = 0
        let finished = end - startTime >= 30 || captured.count >= 3600
        if finished { capturing = false }
        lock.unlock()
        if finished { DispatchQueue.main.async { self.stop() } }
    }
}
