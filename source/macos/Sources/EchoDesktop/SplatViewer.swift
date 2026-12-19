import EchoRendering
import SwiftUI

struct SplatViewer: View {
    let url: URL
    @State private var renderer: SplatRenderer?
    @State private var count = 0
    @State private var error: String?
    @State private var viewport: SplatMetalView?

    var body: some View {
        Group {
            if let error {
                ContentUnavailableView(
                    "Couldn’t display Gaussian cloud", systemImage: "exclamationmark.triangle", description: Text(error)
                )
            } else if let renderer {
                VStack {
                    HStack {
                        Text("\(count.formatted()) Gaussians")
                        Spacer()
                        Menu("View") {
                            ForEach(ModelRenderView.allCases, id: \.rawValue) { direction in
                                Button(direction.rawValue.capitalized) { viewport?.reset(view: direction) }
                            }
                        }.fixedSize()
                        Button("Reset") { viewport?.reset(view: .front) }
                    }.padding(.horizontal)
                    SplatViewport(
                        renderer: renderer,
                        register: { view in
                            DispatchQueue.main.async { viewport = view }
                        }, report: { error = $0 })
                    Text("Drag to orbit · Shift-drag to pan · Scroll or pinch to zoom · Double-click to reset")
                        .foregroundStyle(.secondary)
                }.padding(.vertical)
            } else {
                ProgressView("Opening \(url.lastPathComponent)…")
            }
        }.frame(maxWidth: .infinity, maxHeight: .infinity)
            .task(id: url) {
                do {
                    let cloud = try await SplatCloud.open(url)
                    try Task.checkCancellation()
                    count = cloud.count
                    renderer = try SplatRenderer(cloud: cloud)
                } catch is CancellationError { return } catch { self.error = error.localizedDescription }
            }
            .onDisappear { viewport = nil }
    }
}
