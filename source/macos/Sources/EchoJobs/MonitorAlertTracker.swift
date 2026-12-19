import Foundation

public struct MonitorAlertTracker {
    private var previous: [String: EchoHostJob]?
    private var activity: [String: Date] = [:]
    private var stalled = Set<String>()
    private var lowVolumes = Set<String>()
    private var connected = false

    public init() {}

    public mutating func connection(running: Bool, hasWork: Bool, intentionalStop: Bool = false) -> [MonitorNotice] {
        defer { connected = running }
        guard connected, !running, !intentionalStop else { return [] }
        return [
            MonitorNotice(
                kind: .disconnected, detail: hasWork ? "Check your unfinished jobs in Echo." : "Echo Host is offline.")
        ]
    }

    public mutating func diskSpace(_ available: [String: Int64]) -> [MonitorNotice] {
        let low = Set(available.filter { $0.value < 10_000_000_000 }.keys)
        defer { lowVolumes = low }
        return low.subtracting(lowVolumes).sorted().map {
            MonitorNotice(kind: .lowDisk, detail: "Free space on \($0) to keep processing.")
        }
    }

    public mutating func update(_ jobs: [EchoHostJob], now: Date) -> [MonitorNotice] {
        var notices: [MonitorNotice] = []
        let current = Dictionary(uniqueKeysWithValues: jobs.map { ($0.id, $0) })
        let running = Set(jobs.filter { $0.state == "running" }.map(\.id))
        activity = activity.filter { running.contains($0.key) }
        stalled.formIntersection(running)
        for job in jobs {
            let name = job.projectURL.deletingPathExtension().lastPathComponent
            let old = previous?[job.id]
            if previous != nil {
                if job.startedAt != nil && old?.startedAt == nil {
                    notices.append(MonitorNotice(kind: .started, detail: name))
                }
                if job.isFinished, old?.isFinished != true, let result = MonitorAlert(rawValue: job.state) {
                    notices.append(MonitorNotice(kind: result, detail: name))
                }
            }
            guard running.contains(job.id) else { continue }
            if activity[job.id] == nil || old?.stage != job.stage || old?.progress != job.progress
                || old?.message != job.message
            {
                activity[job.id] = now
                stalled.remove(job.id)
            } else if let last = activity[job.id], now.timeIntervalSince(last) >= 600, stalled.insert(job.id).inserted {
                notices.append(MonitorNotice(kind: .stalled, detail: "\(name) · Check processing in Echo."))
            }
        }
        if let previous, jobs.allSatisfy(\.isFinished),
            jobs.contains(where: { $0.isFinished && previous[$0.id]?.isFinished != true })
        {
            notices.append(MonitorNotice(kind: .queueCompleted, detail: "No jobs remaining in Echo Host."))
        }
        previous = current
        return notices
    }
}
