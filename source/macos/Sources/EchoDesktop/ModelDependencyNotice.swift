import SwiftUI

struct ModelDependencyNotice: View {
    let settings: ProcessingSettings
    @State private var showsAttribution = false
    @State private var cached = false

    private var modelURL: URL {
        let folder = URL.cachesDirectory.appending(path: "Echo/models")
        if settings.usesOptimisedSky {
            return folder.appending(path: "7067d47c05616e2b4b0401d68881dfacf1587ba1db6b1dae380d42e883f46558")
                .appending(path: "deeplab-mobilenetv2-sky.onnx")
        }
        return folder.appending(path: "fea729ab6c5d338bc79ad3d986b073e6faa12c97255eafd78a1f7145326e534e")
            .appending(path: "upernet-convnext-tiny-ade.onnx")
    }

    private var name: String { settings.usesOptimisedSky ? "Sky model · 17.5 MB" : "Scene model · 228 MB" }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            if settings.semanticMode == .off {
                Text("Classification is off. No model download is needed.").font(.caption)
            } else {
                Label(
                    cached ? "\(name) in shared cache" : "\(name) download on first use",
                    systemImage: cached ? "checkmark.circle" : "arrow.down.circle"
                )
                .font(.callout.weight(.medium))
                Text(
                    "Echo downloads the model from Hugging Face if needed. Photos stay on this computer and all projects share the model cache."
                )
                .font(.caption).foregroundStyle(.secondary)
                Text(
                    settings.usesOptimisedSky
                        ? "The sky model card does not specify a licence for the weights."
                        : "Commercial use of the scene model weights remains unresolved."
                )
                .font(.caption).foregroundStyle(.secondary)
            }
            Button("Model source, licenses and attribution…") { showsAttribution = true }
                .font(.caption)
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(.quaternary.opacity(0.4), in: RoundedRectangle(cornerRadius: 8))
        .task(id: modelURL) { cached = FileManager.default.isReadableFile(atPath: modelURL.path) }
        .sheet(isPresented: $showsAttribution) { AttributionView() }
    }
}
