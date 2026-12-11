import SwiftUI
import WebKit

@MainActor
final class MapboxCoordinator: NSObject, WKScriptMessageHandler, WKNavigationDelegate {
    weak var webView: WKWebView?
    var onEvent: (MapEvent) -> Void
    var onFailure: () -> Void
    private var ready = false
    private var token = ""
    private var scene: Data?
    private var sent: Data?
    private var sentToken = ""

    init(onEvent: @escaping (MapEvent) -> Void, onFailure: @escaping () -> Void) {
        self.onEvent = onEvent
        self.onFailure = onFailure
    }

    func update(token: String, scene: MapScene) {
        self.token = token
        self.scene = try? JSONEncoder().encode(scene)
        send()
    }

    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage) {
        guard message.frameInfo.isMainFrame,
            let body = message.body as? [String: Any],
            let data = try? JSONSerialization.data(withJSONObject: body),
            let event = try? JSONDecoder().decode(MapEvent.self, from: data)
        else { return }
        if event.kind == "ready" {
            ready = true
            send()
        } else if event.kind == "failed" {
            onFailure()
        } else {
            onEvent(event)
        }
    }

    private func send() {
        guard ready, let scene, scene != sent || token != sentToken,
            let object = try? JSONSerialization.jsonObject(with: scene)
        else { return }
        sent = scene
        sentToken = token
        let currentToken = token
        Task { [weak self] in
            do {
                _ = try await self?.webView?.callAsyncJavaScript(
                    "window.updateEchoMap(token, scene)", arguments: ["token": currentToken, "scene": object],
                    in: nil, contentWorld: .page)
            } catch { self?.onFailure() }
        }
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        onFailure()
    }

    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) { onFailure() }

    func webView(
        _ webView: WKWebView, decidePolicyFor navigationAction: WKNavigationAction,
        decisionHandler: @escaping (WKNavigationActionPolicy) -> Void
    ) {
        guard let url = navigationAction.request.url else {
            decisionHandler(.cancel)
            return
        }
        if navigationAction.navigationType == .linkActivated {
            if url.scheme == "https" {
                #if os(macOS)
                    NSWorkspace.shared.open(url)
                #else
                    UIApplication.shared.open(url)
                #endif
            }
            decisionHandler(.cancel)
        } else {
            decisionHandler(url.absoluteString == "about:blank" || url.host == "echo-map.invalid" ? .allow : .cancel)
        }
    }

    func stop() {
        webView?.configuration.userContentController.removeScriptMessageHandler(forName: "echoMap")
        webView?.stopLoading()
        webView?.navigationDelegate = nil
    }
}
