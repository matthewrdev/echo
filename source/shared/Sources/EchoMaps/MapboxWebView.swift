import SwiftUI
import WebKit

@MainActor
struct MapboxWebView {
    let token: String
    let scene: MapScene
    let onEvent: (MapEvent) -> Void
    let onFailure: () -> Void

    func makeCoordinator() -> MapboxCoordinator {
        MapboxCoordinator(onEvent: onEvent, onFailure: onFailure)
    }

    func makeView(coordinator: MapboxCoordinator) -> WKWebView {
        let configuration = WKWebViewConfiguration()
        configuration.websiteDataStore = .nonPersistent()
        configuration.userContentController.add(coordinator, name: "echoMap")
        let view = WKWebView(frame: .zero, configuration: configuration)
        view.navigationDelegate = coordinator
        coordinator.webView = view
        guard let url = Bundle.module.url(forResource: "map", withExtension: "html"),
            let html = try? String(contentsOf: url, encoding: .utf8)
        else {
            Task { @MainActor in onFailure() }
            return view
        }
        view.loadHTMLString(html, baseURL: URL(string: "https://echo-map.invalid/"))
        return view
    }

    func update(_ coordinator: MapboxCoordinator) {
        coordinator.onEvent = onEvent
        coordinator.onFailure = onFailure
        coordinator.update(token: token, scene: scene)
    }
}

#if os(macOS)
    extension MapboxWebView: NSViewRepresentable {
        func makeNSView(context: Context) -> WKWebView { makeView(coordinator: context.coordinator) }
        func updateNSView(_ view: WKWebView, context: Context) { update(context.coordinator) }
        static func dismantleNSView(_ view: WKWebView, coordinator: MapboxCoordinator) { coordinator.stop() }
    }
#else
    extension MapboxWebView: UIViewRepresentable {
        func makeUIView(context: Context) -> WKWebView { makeView(coordinator: context.coordinator) }
        func updateUIView(_ view: WKWebView, context: Context) { update(context.coordinator) }
        static func dismantleUIView(_ view: WKWebView, coordinator: MapboxCoordinator) { coordinator.stop() }
    }
#endif
