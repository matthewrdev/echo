import EchoJobs
import SwiftUI

struct EchoMonitorApp: App {
    @NSApplicationDelegateAdaptor(MonitorDelegate.self) private var delegate
    @StateObject private var model: MonitorModel

    init() {
        let desktop = Bundle.main.bundleURL.deletingLastPathComponent().deletingLastPathComponent()
            .deletingLastPathComponent()
        let client = HostCommandClient(executable: desktop.appendingPathComponent("Contents/MacOS/echo"))
        let monitor = MonitorModel(
            client: client,
            registry: HostJobRegistry(environment: ProcessInfo.processInfo.environment, home: .homeDirectory),
            desktop: desktop,
            notifications: MonitorNotifications(makeCenter: { .current() }, defaults: .standard))
        _model = StateObject(wrappedValue: monitor)
        delegate.review = HostQuitReview(client: client, name: "Monitor")
        delegate.didLaunch = { monitor.start() }
    }

    var body: some Scene {
        MenuBarExtra {
            HostMenu(model: model)
        } label: {
            let active = model.jobs.filter { !$0.isFinished }.count
            Image(nsImage: model.icon)
                .accessibilityLabel(model.working ? "Echo Host working" : "Echo Host")
            if model.error != nil {
                Image(systemName: "exclamationmark.circle").accessibilityLabel("Host error")
            }
            if active > 0 { Text("\(active)") }
        }.menuBarExtraStyle(.window)
    }
}
