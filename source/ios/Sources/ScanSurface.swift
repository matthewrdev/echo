import ARKit
import SwiftUI

struct ScanSurface: UIViewRepresentable {
    let session: ScanSession

    func makeUIView(context: Context) -> ARSCNView { session.view }
    func updateUIView(_ uiView: ARSCNView, context: Context) {}
}
