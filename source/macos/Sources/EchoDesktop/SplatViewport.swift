import EchoRendering
import SwiftUI

struct SplatViewport: NSViewRepresentable {
    let renderer: SplatRenderer
    let register: (SplatMetalView) -> Void
    let report: (String) -> Void

    func makeNSView(context: Context) -> SplatMetalView {
        let view = SplatMetalView(renderer: renderer, report: report)
        register(view)
        return view
    }
    func updateNSView(_ nsView: SplatMetalView, context: Context) {}
}
