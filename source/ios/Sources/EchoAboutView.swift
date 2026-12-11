import EchoMaps
import EchoMobile
import EchoMobileEngine
import SwiftUI

#if DEBUG
    import Ansight
#endif

struct EchoAboutView: View {
    @ObservedObject var model: CaptureViewModel
    @Environment(\.dismiss) private var dismiss
    @State private var connecting = false
    @State private var connectionMessage: String?
    @State private var runs = 0
    @State private var freeSpace: String?

    var body: some View {
        NavigationStack {
            List {
                Section {
                    HStack(spacing: 16) {
                        Image("EchoMark").resizable().scaledToFit().frame(width: 64, height: 64)
                        VStack(alignment: .leading) {
                            Text("Echo").font(.title2.bold())
                            Text("Turn photos into 3D models").font(.subheadline)
                            Text("Version \(version) · Build \(build)").font(.caption).foregroundStyle(.secondary)
                        }
                    }.padding(.vertical, 8)
                }
                Section {
                    Text(
                        "Echo builds a 3D model by matching details in photos taken from different angles. This is called photogrammetry. Take photos with your phone, import them from a drone, then build and explore your model."
                    )
                }
                Section("Maps") {
                    NavigationLink("Map provider settings") { MapboxSettingsView() }
                }
                Section("On this device") {
                    LabeledContent("Captures", value: "\(model.projects.count)")
                    LabeledContent("Saved runs", value: "\(runs)")
                    if let freeSpace { LabeledContent("Available storage", value: freeSpace) }
                    LabeledContent("Device", value: UIDevice.current.model)
                    LabeledContent(
                        "Memory",
                        value: ByteCountFormatter.string(
                            fromByteCount: Int64(ProcessInfo.processInfo.physicalMemory), countStyle: .memory))
                    LabeledContent("System", value: "\(UIDevice.current.systemName) \(UIDevice.current.systemVersion)")
                }
                Section("App details") {
                    LabeledContent("Version", value: version)
                    LabeledContent("Build", value: build)
                    LabeledContent("App", value: Bundle.main.bundleIdentifier ?? "Echo")
                    ShareLink("Share app details", item: appDetails)
                    Text("© Alpha Outdoors").font(.caption).foregroundStyle(.secondary)
                }
                Section("Privacy") {
                    Text(
                        "Your photos and models stay on this device unless you choose to share them. Maps load imagery from Mapbox."
                    )
                    Button("Camera and location permissions", systemImage: "gear") {
                        if let url = URL(string: UIApplication.openSettingsURLString) { UIApplication.shared.open(url) }
                    }
                }
                #if DEBUG
                    Section("Developer tools") {
                        Button("Connect Ansight", systemImage: "qrcode.viewfinder") {
                            connecting = true
                            Task {
                                let result = await AnsightRuntime.shared.connect(
                                    .qrCode(title: "Scan Ansight Enrollment QR"))
                                connectionMessage = result.success ? "Connected to Ansight." : result.message
                                connecting = false
                            }
                        }.disabled(connecting).accessibilityIdentifier("connect-ansight")
                        if let connectionMessage { Text(connectionMessage) }
                    }
                #endif
                Section("Licenses") {
                    NavigationLink("Osmosis font") {
                        ScrollView {
                            Text(license).font(.caption).textSelection(.enabled).padding()
                        }.navigationTitle("Osmosis")
                    }
                }
            }
            .navigationTitle("About Echo").navigationBarTitleDisplayMode(.inline)
            .toolbar { Button("Done") { dismiss() } }
            .task {
                runs = (try? model.reviewLibrary.reviews().count) ?? 0
                if let directory = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask).first,
                    let bytes = try? directory.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey])
                        .volumeAvailableCapacityForImportantUsage
                {
                    freeSpace = ByteCountFormatter.string(fromByteCount: bytes, countStyle: .file)
                }
            }
        }
    }

    private var appDetails: String {
        """
        Echo \(version) (\(build))
        App: \(Bundle.main.bundleIdentifier ?? "Echo")
        Device: \(UIDevice.current.model)
        System: \(UIDevice.current.systemName) \(UIDevice.current.systemVersion)
        Memory: \(ByteCountFormatter.string(fromByteCount: Int64(ProcessInfo.processInfo.physicalMemory), countStyle: .memory))
        Available storage: \(freeSpace ?? "Unknown")
        Captures: \(model.projects.count)
        Saved runs: \(runs)
        """
    }

    private var version: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "Unknown"
    }
    private var build: String { Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "Unknown" }
    private var license: String {
        guard let url = Bundle.main.url(forResource: "Osmosis", withExtension: "txt"),
            let text = try? String(contentsOf: url, encoding: .utf8)
        else { return "License text unavailable." }
        return text
    }
}
