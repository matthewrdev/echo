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
                            Text("Capture and reconstruct on iPhone").font(.subheadline)
                            Text("Version \(version) · Build \(build)").font(.caption).foregroundStyle(.secondary)
                        }
                    }.padding(.vertical, 8)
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
                Section("On this device") {
                    LabeledContent("Captures", value: "\(model.projects.count)")
                    LabeledContent("Saved runs", value: "\(runs)")
                    if let freeSpace { LabeledContent("Available storage", value: freeSpace) }
                    LabeledContent("System", value: "\(UIDevice.current.systemName) \(UIDevice.current.systemVersion)")
                }
                Section("Processing") {
                    Text(
                        "Echo’s embedded .NET engine processes photographs locally. The full pipeline includes features, matching, alignment, depth, dense cloud, fusion, mesh, texture and GLB export."
                    )
                    Text(
                        "Photo budgets: Low 40 · Medium 75 · High 110 · Ultra 150. Original captures are unlimited by these budgets. Each processing run and its outputs are saved separately."
                    )
                    LabeledContent("Native engine interface", value: "\(echo_mobile_version())")
                }
                Section("Capture and privacy") {
                    Text(
                        "Original photographs and metadata are stored on this device. Location access is optional. You choose when to hand a capture to Echo desktop over the local network."
                    )
                    Text(
                        "Capture guidance uses reduced camera frames locally. The mini-map uses Apple Maps; uncached map imagery needs a connection."
                    )
                    #if DEBUG
                        Text("This development build includes Ansight diagnostics for connected debugging sessions.")
                    #endif
                    Button("Camera and location permissions", systemImage: "gear") {
                        if let url = URL(string: UIApplication.openSettingsURLString) { UIApplication.shared.open(url) }
                    }
                }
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
