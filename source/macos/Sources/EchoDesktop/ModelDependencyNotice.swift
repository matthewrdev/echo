import SwiftUI

struct ModelDependencyNotice: View {
    @State private var showsAttribution = false

    @State private var cached = false

    private var modelURL: URL {
        URL.cachesDirectory
            .appending(path: "Echo/models/fea729ab6c5d338bc79ad3d986b073e6faa12c97255eafd78a1f7145326e534e")
            .appending(path: "upernet-convnext-tiny-ade.onnx")
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Label(
                cached ? "Model in shared cache · 228 MB" : "Optional model download · 228 MB",
                systemImage: cached ? "checkmark.circle" : "arrow.down.circle"
            )
            .font(.callout.weight(.medium))
            Text(
                "These options use a pretrained model to identify sky, rock and vegetation. Echo downloads it from Hugging Face if needed. Echo shares the cached model across projects and processes photographs on this computer. Compatible photo classifications are also reused."
            )
            .font(.caption).foregroundStyle(.secondary)
            Text("The model declares an MIT license; commercial use of its trained weights remains unresolved.")
                .font(.caption).foregroundStyle(.secondary)
            Button("Model source, licenses and attribution…") { showsAttribution = true }
                .font(.caption)
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(.quaternary.opacity(0.4), in: RoundedRectangle(cornerRadius: 8))
        .onAppear { cached = FileManager.default.isReadableFile(atPath: modelURL.path) }
        .sheet(isPresented: $showsAttribution) { AttributionView() }
    }
}
