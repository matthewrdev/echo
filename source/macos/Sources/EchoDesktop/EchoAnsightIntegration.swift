#if ECHO_ANSIGHT
    import Ansight
    import AnsightCore
    import AppKit

    @MainActor
    final class EchoAnsightIntegration {
        private let runtime: AnsightRuntime
        private let diagnostics: EchoViewerDiagnostics
        private let screenCapture: EchoAnsightScreenCapture

        init(runtime: AnsightRuntime, diagnostics: EchoViewerDiagnostics, screenCapture: EchoAnsightScreenCapture) {
            self.runtime = runtime
            self.diagnostics = diagnostics
            self.screenCapture = screenCapture
        }

        func start() {
            do {
                let tools = makeTools()
                var guardPolicy = AnsightToolGuard.unconfigured
                for tool in tools {
                    guardPolicy = guardPolicy.granting(tool.descriptor.id, through: tool.descriptor.policy)
                }
                setenv("ANSIGHT_ALLOW_REMOTE_TOOLS", "true", 1)
                try runtime.initializeAndActivateAnsightSdk(
                    configureOptions: { options in
                        options.withToolGuard(guardPolicy)
                            .withoutNetworkCapture().withoutTouchCapture().withoutSessionJpegCapture()
                            .withoutConnectivityCapture().withoutCrashCapture()
                            .withoutFramesPerSecond().withoutDefaultMemoryChannels(.all)
                            .withLifecycleCapture(.disabled)
                    }, remoteToolOptions: nil)
                for tool in tools { try runtime.registerTool(tool, replaceExisting: true) }
                screenCapture.start()
            } catch { NSLog("Echo Ansight connection failed: %@", error.localizedDescription) }
        }

        private func makeTools() -> [EchoRemoteTool] {
            let diagnostics = diagnostics
            return [
                tool(
                    "viewer_state", "Viewer state",
                    "Open viewer identities, geometry counts, cameras and current project/run artifacts."
                ) { _ in
                    try Self.onMain { try Self.json(diagnostics.state()) }
                },
                tool(
                    "camera_get", "Read camera",
                    "Current camera position, target, projection and column-major world transform.",
                    arguments: ["window"]
                ) { args in
                    try Self.onMain { try Self.json(diagnostics.camera(diagnostics.viewer(args))) }
                },
                tool(
                    "camera_set", "Move camera",
                    "Set action: fit, north, east, top or lookAt. lookAt requires position and target as JSON arrays [x,y,z]. Changes only the viewer.",
                    policy: .write, arguments: ["window", "action", "position", "target"]
                ) { args in
                    try Self.onMain { try Self.json(diagnostics.setCamera(args)) }
                },
                tool(
                    "display_set", "Show back faces",
                    "Set showBackFaces to true or false. Updates the viewer toggle and remembers the preference.",
                    policy: .write, arguments: ["window", "showBackFaces"]
                ) { args in
                    try Self.onMain { try Self.json(diagnostics.display(args)) }
                },
                tool(
                    "surface_pick", "Pick surface",
                    "Pick x,y normalized 0–1 from the viewport top-left; returns visible triangle, world position, normal and UV, or hit=false.",
                    arguments: ["window", "x", "y"]
                ) { args in
                    try Self.onMain { try Self.json(diagnostics.pick(args)) }
                },
                tool(
                    "mesh_boundaries", "Inspect mesh boundaries",
                    "Analyze visible triangles with exact-position welding across UV seams. Returns open edges, non-manifold edges and largest boundary components (including exterior perimeter). limit: 1–100, default 20. Maximum 3 million triangles.",
                    arguments: ["window", "limit"]
                ) { args in
                    guard let limit = Int(args["limit"] ?? "20"), (1...100).contains(limit) else {
                        throw NSError(
                            domain: "EchoDiagnostics", code: 1,
                            userInfo: [NSLocalizedDescriptionKey: "limit must be 1–100."])
                    }
                    let parts = try Self.onMain { diagnostics.meshParts(try diagnostics.viewer(args)) }
                    let report = try MeshBoundaryAnalyzer().analyze(parts, limit: limit)
                    return try JSONDecoder().decode(AnsightCore.JSONValue.self, from: JSONEncoder().encode(report))
                },
                tool(
                    "viewport_capture", "Capture current view",
                    "Capture only the selected 3D viewport to a temporary PNG; returns its local path and camera. No arbitrary output path.",
                    arguments: ["window"]
                ) { args in
                    try Self.onMain { try Self.json(diagnostics.capture(args)) }
                },
            ]
        }

        private func tool(
            _ id: String, _ name: String, _ description: String, policy: AnsightToolPolicy = .read,
            arguments: [String] = [], operation: @escaping @Sendable ([String: String]) throws -> AnsightCore.JSONValue
        ) -> EchoRemoteTool {
            let properties = Dictionary(
                uniqueKeysWithValues: arguments.map { ($0, AnsightCore.JSONValue.object(["type": .string("string")])) })
            return EchoRemoteTool(
                descriptor: AnsightToolDescriptor(
                    id: "echo.\(id)", name: name, description: description, category: "echo", policy: policy,
                    keywords: "mesh viewer cliffs holes camera",
                    argumentsSchema: AnsightToolSchema(
                        json: .object([
                            "type": .string("object"), "properties": .object(properties),
                            "additionalProperties": .bool(false),
                        ]))),
                allowedArguments: Set(arguments), operation: operation)
        }

        nonisolated private static func onMain<T>(_ action: @MainActor () throws -> T) rethrows -> T {
            if Thread.isMainThread { return try MainActor.assumeIsolated { try action() } }
            return try DispatchQueue.main.sync { try MainActor.assumeIsolated { try action() } }
        }

        nonisolated private static func json(_ object: [String: Any]) throws -> AnsightCore.JSONValue {
            try JSONDecoder().decode(AnsightCore.JSONValue.self, from: JSONSerialization.data(withJSONObject: object))
        }
    }
#endif
